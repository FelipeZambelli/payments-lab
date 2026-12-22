# payments-lab — Tópico 1 (observabilidade)

## Escopo liberado
- OpenTelemetry SDK (.NET) em Autorizador.Api e Terminal.Worker: traces, métricas e logs via OTLP.
- Configuração só por variáveis OTEL_* padrão (endpoint, service.name, resource attributes).
- Propagação W3C Trace Context nos headers das mensagens RabbitMQ (inject no publish, extract no consume),
  seguindo as semantic conventions de messaging.
- Spans manuais: autorizacao.criar, autorizacao.confirmar. Métricas de negócio via System.Diagnostics.Metrics
  (Meter "PaymentsLab"), SEM terminalId como atributo de métrica.
- Novos botões de caos: CHAOS_MEMORY_LEAK (Semana 5).
- Stack de observabilidade em deploy/compose/observability/, ligada por compose override, para o Lab ainda
  subir sem ela:
  - Semana 3 (escopo reduzido): OpenTelemetry Collector contrib como gateway único. Agent por nó e tail
    sampling ficam fora do Lab.
  - Semana 4: Elastic como backend do Lab.
    - Ambiente de referência: Elastic self-managed 8.10, licença Basic. O Lab o espelha localmente
      (Elasticsearch, Kibana e APM Server na última patch da 8.10, imagens arm64), no override
      compose.elastic-local.yml: Collector gateway → APM Server por OTLP protobuf, só para esse destino.
    - Comparação: trial do Elastic Cloud Hosted 9.5, via endpoint OTLP gerenciado (Managed OTLP), no override
      compose.elastic.yml, com fan-out para o Aspire.
    - Um cenário por vez (troca de override). Sem nenhum dos dois, o Lab funciona só com o Aspire.
    - Fallback documentado, sem implementar: EDOT Collector gateway.
  - Pyroscope (Semana 5).
  - Semana 6: SLOs no Elastic; ferramenta definida no plano da semana.
- Fora do escopo liberado: Prometheus, Loki, Tempo e Grafana.

## Regras
- Nenhum PAN, cartaoToken completo ou valor em atributos de span/métrica ou em baggage.
- Única exceção ao "nunca gerar PAN": o PAN público de teste 4111111111111111, só no endpoint de debug
  (ativo apenas com LAB_DEBUG_PAN=true, desligado por padrão) e no teste automatizado de redação. O caso
  negativo do teste é 4111111111111112 (não passa no Luhn; não é cartão). O PAN de teste nunca vai para
  seeds, fixtures de banco, logs versionados, README com saída real ou mensagens de commit. Allowlist do
  gitleaks só por caminho desses arquivos, nunca por regex global.
- Logs com message templates (sem interpolação de string) e sem logar objetos de request inteiros.
- Tudo deve rodar no MacBook M1 (ARM64); imagens amd64 só onde não houver alternativa, com platform explícito.
- Segredos do Elastic só no .env local: endpoints e API keys do trial; senhas, secret token do APM Server e chave
  de criptografia do Kibana do 8.10 local. Nunca versionados nem impressos em log, README, saída de script ou
  mensagem de commit. Nada de `docker compose config` em roteiros (imprime variáveis).

## Aceite (Semana 1)
- Um POST /autorizacoes gera um único trace com spans de HTTP, SQL, publish, process e confirmação,
  visível no dashboard standalone do Aspire.

## Estrutura (criar cada pasta só na semana em que for usada)
deploy/compose/observability/
├── collector-gateway.yaml        # Semana 3 (gateway único; sem agent)
├── collector-elastic.yaml        # Semana 4 (comparação: pipelines e exporter para o Managed OTLP do trial 9.5)
├── collector-elastic-local.yaml  # Semana 4 (referência: exporter para o APM Server 8.10 local)
├── elastic-local/                # Semana 4 (configs de Elasticsearch, Kibana e APM Server 8.10 e setup)
└── pyroscope/                    # Semana 5
deploy/compose/
├── compose.elastic.yml           # Semana 4 (override do trial 9.5)
└── compose.elastic-local.yml     # Semana 4 (override do 8.10 local)
docs/
├── adr/                        # mini-ADRs do Lab (ex.: APM Server 8.10 vs. Managed OTLP 9.5, Semana 4)
├── runbooks/                   # Semanas 5 e 7
└── postmortems/                # Semana 7