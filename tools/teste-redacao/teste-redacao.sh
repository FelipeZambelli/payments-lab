#!/usr/bin/env bash
# Teste automatizado de redação de PAN (Tópico 1, Semana 3). Exceção pedida ao "nada de testes" do SPEC.md.
#
# Sobe api + otel-collector com o compose.teste-redacao.yml (LAB_DEBUG_PAN=true e exporter "file" no gateway),
# chama os endpoints de debug que injetam o PAN público de teste e procura o PAN em tudo o que sai:
#   - a saída do Collector (traces, métricas e logs, depois de todos os processors);
#   - o stdout e o stderr de api, worker e otel-collector (docker compose logs).
# Falha (exit 1) se o PAN aparecer em qualquer lugar, se o número não-Luhn tiver sido mascarado, ou se a
# máscara não aparecer (sinal descartado em vez de mascarado não conta como redação).
#
# No fim, sempre: recria api e otel-collector sem o override (flag de debug desligada, logs do container com
# PAN descartados) e apaga o diretório temporário da saída. Nada é copiado como evidência.
#
# Uso (com o Lab de pé pelos três -f: docker-compose.yml, compose.aspire.yml, compose.collector.yml):
#   tools/teste-redacao/teste-redacao.sh                  # as duas camadas (SDK + Collector)
#   tools/teste-redacao/teste-redacao.sh --camada sdk        # só a camada 1: Collector sem processors de redação
#   tools/teste-redacao/teste-redacao.sh --camada collector  # só a camada 2: OTLP cru no gateway, sem SDK

set -euo pipefail

camada="ambas"
while [[ $# -gt 0 ]]; do
    case "$1" in
        --camada) camada="${2:-}"; shift 2 ;;
        *) echo "uso: $0 [--camada sdk|collector]" >&2; exit 2 ;;
    esac
done
case "$camada" in
    ambas|collector) export TESTE_REDACAO_CONFIG="collector-teste-redacao.yaml" ;;
    sdk)             export TESTE_REDACAO_CONFIG="collector-teste-redacao-sdk.yaml" ;;
    *) echo "--camada deve ser sdk ou collector (ou omitida para as duas camadas)" >&2; exit 2 ;;
esac

# PAN público de teste e caso negativo: únicos números de cartão permitidos no repo (ver CLAUDE.md).
readonly PAN_TESTE="4111111111111111"
readonly NAO_LUHN="4111111111111112"   # não passa no Luhn: não é cartão, tem que sair intacto
readonly MASCARA="411111******1111"    # 6 primeiros + 4 últimos

readonly API_URL="${API_URL:-http://localhost:8080}"
readonly ESPERA_FLUSH_S="${ESPERA_FLUSH_S:-15}"   # batch do SDK (5 s) + batch e flush do Collector

cd "$(dirname "$0")/../../deploy/compose"
readonly ARQUIVOS_LAB="docker-compose.yml:compose.aspire.yml:compose.collector.yml"

SAIDA_TESTE_REDACAO="$(mktemp -d)"
export SAIDA_TESTE_REDACAO
chmod 777 "$SAIDA_TESTE_REDACAO"   # o Collector roda como usuário não-root dentro do container
readonly SAIDA="$SAIDA_TESTE_REDACAO/telemetria.jsonl"

restaurar() {
    echo
    echo "==> Restaurando api e otel-collector sem o override de teste"
    COMPOSE_FILE="$ARQUIVOS_LAB" docker compose up -d --no-deps --force-recreate --wait api otel-collector \
        >/dev/null 2>&1 || echo "AVISO: falha ao restaurar; rode o up com os três -f manualmente."
    rm -rf "$SAIDA_TESTE_REDACAO"
}
trap restaurar EXIT

export COMPOSE_FILE="$ARQUIVOS_LAB:compose.teste-redacao.yml"
inicio="$(date -u +%Y-%m-%dT%H:%M:%SZ)"

echo "==> Camada testada: $camada (config extra do Collector: $TESTE_REDACAO_CONFIG)"
echo "==> Subindo api (LAB_DEBUG_PAN=true) e otel-collector (exporter file)"
docker compose up -d --build --no-deps --force-recreate --wait api otel-collector >/dev/null

if [[ "$camada" == "collector" ]]; then
    # OTLP/HTTP JSON cru direto no gateway: nada passa pelo SDK, então só a camada 2 pode mascarar.
    # Cobre: chave conhecida de texto livre (PAN antes e depois do não-Luhn: as duas passadas do OTTL),
    # chave desconhecida (a allowlist tem que remover), status, evento exception, corpo e atributos de log
    # e atributo desconhecido em métrica.
    agora="$(date +%s)000000000"
    otlp() { curl -s -o /dev/null -w '%{http_code}' -X POST "http://localhost:4318/v1/$1" -H 'Content-Type: application/json' -d "$2"; }
    attr() { printf '{"key":"%s","value":{"stringValue":"%s"}}' "$1" "$2"; }
    recurso="{\"attributes\":[$(attr service.name teste-redacao)]}"

    status_traces="$(otlp traces "{\"resourceSpans\":[{\"resource\":$recurso,\"scopeSpans\":[{\"spans\":[{
        \"traceId\":\"0af7651916cd43dd8448eb211c80319c\",\"spanId\":\"b7ad6b7169203331\",\"name\":\"teste.redacao\",\"kind\":1,
        \"startTimeUnixNano\":\"$agora\",\"endTimeUnixNano\":\"$agora\",
        \"attributes\":[$(attr error.type "cartao $PAN_TESTE ref $NAO_LUHN"),$(attr url.path "/x/$NAO_LUHN/$PAN_TESTE"),$(attr lab.debug.texto "$PAN_TESTE")],
        \"status\":{\"code\":2,\"message\":\"falha com $PAN_TESTE\"},
        \"events\":[{\"timeUnixNano\":\"$agora\",\"name\":\"exception\",\"attributes\":[$(attr exception.message "ref $NAO_LUHN cartao $PAN_TESTE"),$(attr exception.stacktrace "Erro: cartao $PAN_TESTE\\n   em X.Y()")]}]}]}]}]}")"
    status_logs="$(otlp logs "{\"resourceLogs\":[{\"resource\":$recurso,\"scopeLogs\":[{\"logRecords\":[{
        \"timeUnixNano\":\"$agora\",\"severityNumber\":13,\"body\":{\"stringValue\":\"ref $NAO_LUHN cartao $PAN_TESTE\"},
        \"attributes\":[$(attr exception.message "cartao $PAN_TESTE"),$(attr Erro "ref $NAO_LUHN"),$(attr Cartao "$PAN_TESTE")]}]}]}]}")"
    status_metricas="$(otlp metrics "{\"resourceMetrics\":[{\"resource\":$recurso,\"scopeMetrics\":[{\"metrics\":[{
        \"name\":\"teste.redacao\",\"gauge\":{\"dataPoints\":[{\"timeUnixNano\":\"$agora\",\"asInt\":\"1\",
        \"attributes\":[$(attr lab.debug.cartao "$PAN_TESTE")]}]}}]}]}]}")"
    echo "==> OTLP cru no gateway (sem SDK): traces=$status_traces logs=$status_logs metrics=$status_metricas (esperado 200)"
    if [[ "$status_traces" != "200" || "$status_logs" != "200" || "$status_metricas" != "200" ]]; then
        echo "FALHOU: o gateway não aceitou o OTLP de teste."
        exit 1
    fi
else
    echo "==> Chamando os endpoints de debug"
    status_injetar="$(curl -s -o /dev/null -w '%{http_code}' -X POST "$API_URL/debug/pan")"
    status_nao_tratada="$(curl -s -o /dev/null -w '%{http_code}' -X POST "$API_URL/debug/pan/nao-tratada")"
    echo "    POST /debug/pan             -> $status_injetar (esperado 200)"
    echo "    POST /debug/pan/nao-tratada -> $status_nao_tratada (esperado 500)"
    if [[ "$status_injetar" != "200" || "$status_nao_tratada" != "500" ]]; then
        echo "FALHOU: endpoints de debug não responderam como esperado (LAB_DEBUG_PAN ligada?)."
        exit 1
    fi
fi

echo "==> Esperando ${ESPERA_FLUSH_S}s pelo export (SDK -> Collector -> arquivo)"
sleep "$ESPERA_FLUSH_S"

falhas=0
falhar() { echo "  FALHA: $*"; falhas=$((falhas + 1)); }

# Conta ocorrências (texto literal) no stdin. "|| true": zero ocorrências não pode derrubar o script (pipefail).
contar() { { grep -oF -- "$1" || true; } | grep -c . || true; }

# Saída do Collector: uma linha por objeto OTLP; o sinal sai da chave raiz.
linhas_do_sinal() { grep -E "^\{\"$1\"" "$SAIDA" 2>/dev/null || true; }

echo
echo "==> Saída do Collector (depois dos processors)"
if [[ ! -s "$SAIDA" ]]; then
    falhar "o Collector não gravou nada em telemetria.jsonl"
else
    for sinal in resourceSpans resourceLogs resourceMetrics; do
        linhas="$(linhas_do_sinal "$sinal")"
        total="$(printf '%s' "$linhas" | grep -c . || true)"
        pan="$(printf '%s' "$linhas" | contar "$PAN_TESTE")"
        mascara="$(printf '%s' "$linhas" | contar "$MASCARA")"
        nao_luhn="$(printf '%s' "$linhas" | contar "$NAO_LUHN")"
        printf '    %-16s linhas=%-4s PAN=%-4s máscara=%-4s não-Luhn=%s\n' "$sinal" "$total" "$pan" "$mascara" "$nao_luhn"
        [[ "$pan" -eq 0 ]] || falhar "PAN de teste em $sinal ($pan ocorrências)"
    done
    grep -qF "$NAO_LUHN" "$SAIDA" || falhar "o número não-Luhn sumiu (a redação mascarou o que não é cartão, ou o sinal não chegou)"
    grep -qF "$MASCARA" "$SAIDA" || falhar "a máscara $MASCARA não aparece (PAN não foi mascarado em lugar nenhum)"
fi

# Opcional: INVENTARIO=arquivo grava só os NOMES das chaves de atributo por sinal e nível (resource, scope,
# span, evento, log, datapoint), nunca valores. Base da allowlist do processor redaction (etapa 3.5).
if [[ -n "${INVENTARIO:-}" && -s "$SAIDA" ]]; then
    python3 -I - "$SAIDA" > "$INVENTARIO" <<'PY'
import json, sys
chaves = set()
def attrs(sinal, nivel, obj):
    for a in obj.get("attributes", []) or []:
        chaves.add((sinal, nivel, a["key"]))
with open(sys.argv[1]) as f:
    for linha in f:
        o = json.loads(linha)
        for rs in o.get("resourceSpans", []):
            attrs("traces", "resource", rs.get("resource", {}))
            for ss in rs.get("scopeSpans", []):
                for s in ss.get("spans", []):
                    attrs("traces", "span", s)
                    for e in s.get("events", []) or []:
                        attrs("traces", "evento", e)
        for rl in o.get("resourceLogs", []):
            attrs("logs", "resource", rl.get("resource", {}))
            for sl in rl.get("scopeLogs", []):
                for r in sl.get("logRecords", []):
                    attrs("logs", "log", r)
        for rm in o.get("resourceMetrics", []):
            attrs("metrics", "resource", rm.get("resource", {}))
            for sm in rm.get("scopeMetrics", []):
                for m in sm.get("metrics", []):
                    for tipo in ("sum", "gauge", "histogram", "exponentialHistogram", "summary"):
                        for dp in (m.get(tipo) or {}).get("dataPoints", []):
                            attrs("metrics", "datapoint", dp)
for sinal, nivel, chave in sorted(chaves):
    print(f"{sinal}\t{nivel}\t{chave}")
PY
    echo "==> Inventário de chaves (sem valores) em $INVENTARIO"
fi

echo
echo "==> Stdout dos containers (desde $inicio)"
for servico in api worker otel-collector; do
    pan="$(docker compose logs --no-log-prefix --since "$inicio" "$servico" 2>&1 | contar "$PAN_TESTE")"
    printf '    %-16s PAN=%s\n' "$servico" "$pan"
    [[ "$pan" -eq 0 ]] || falhar "PAN de teste no stdout de $servico ($pan ocorrências)"
done

echo
if [[ "$falhas" -gt 0 ]]; then
    echo "RESULTADO: FALHOU ($falhas problema(s))"
    exit 1
fi
echo "RESULTADO: OK (nenhum PAN em nenhum sinal; não-Luhn intacto; máscara presente)"
