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
  - Elastic como backend do Lab: Collector gateway → EDOT Collector gateway → Elasticsearch + Kibana.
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

## Aceite (Semana 1)
- Um POST /autorizacoes gera um único trace com spans de HTTP, SQL, publish, process e confirmação,
  visível no dashboard standalone do Aspire.

## Estrutura (criar cada pasta só na semana em que for usada)
deploy/compose/observability/
├── collector-gateway.yaml      # Semana 3 (gateway único; sem agent)
├── edot-gateway.yaml           # Semana 4 (EDOT Collector gateway)
├── elastic/                    # Semana 4 (Elasticsearch + Kibana)
└── pyroscope/                  # Semana 5
docs/
├── adr/                        # mini-ADRs do Lab (ex.: Collector vs. Alloy, Semana 4)
├── runbooks/                   # Semanas 5 e 7
└── postmortems/                # Semana 7