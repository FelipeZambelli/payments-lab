# payments-lab

Laboratório pessoal de estudos de DevOps/Cloud. Simula, de forma **simplificada e fictícia**, um backend
de pagamentos TEF: uma API recebe pedidos de autorização e os entrega a terminais por meio de filas
RabbitMQ (uma fila por terminal). **Não é produção.**

- Nenhum número de cartão (PAN) é aceito ou armazenado: o cartão é sempre um `cartaoToken` (Guid).
- Domínio 100% fictício (bandeiras como "Orbita" e "Cometa" são inventadas).
- Especificação completa em [SPEC.md](SPEC.md).

## Arquitetura

```mermaid
flowchart LR
    LG[tools/LoadGen] -- POST /autorizacoes --> API[Autorizador.Api]
    API -- grava / atualiza --> SQL[(SQL Server<br/>PaymentsLab)]
    API -- AutorizacaoCriada<br/>routing key terminal.{id} --> EX{{exchange topic<br/>terminais}}
    EX --> Q1[[fila terminal.1]]
    EX --> Qn[[... terminal.50]]
    Q1 --> W[Terminal.Worker]
    Qn --> W
    W -- POST /autorizacoes/{id}/confirmacao --> API
    Q1 -. rejeitadas .-> DLX{{terminais.dlx}} --> DLQ[[terminais.dlq]]
```

1. `POST /autorizacoes` grava a autorização como **Pendente** e publica `AutorizacaoCriada` na exchange
   `terminais` com routing key `terminal.{terminalId}`. Responde `202 {autorizacaoId}`.
   A mesma `idempotencyKey` sempre devolve o mesmo `autorizacaoId`, sem publicar de novo.
2. O **Terminal.Worker** consome as filas `terminal.{id}`, simula a resposta do emissor (aprovada ou negada,
   ver `LAB_TAXA_NEGADA`) e a envia à API. O ack só acontece depois que a API respondeu 2xx.
3. A confirmação muda o status para **Aprovada** ou **Negada** (com o código de resposta) e publica
   `AutorizacaoConfirmada` (routing key `confirmacao.{id}`). Negada é um resultado de negócio, não um erro.

| Projeto | O que é |
|---|---|
| `src/Lab.Contracts` | Records das mensagens e nomes da topologia RabbitMQ |
| `src/Autorizador.Api` | ASP.NET Core Minimal API + Dapper; migrations DbUp rodam no startup |
| `src/Terminal.Worker` | `BackgroundService` que consome as filas dos terminais |
| `tools/LoadGen` | Console que gera carga aleatória |
| `deploy/compose` | Docker Compose com tudo |

## Pré-requisitos

- Docker Desktop. **Em Mac Apple Silicon**: *Settings → General → "Use Rosetta for x86_64/amd64
  emulation"* ligado. O SQL Server 2022 não tem imagem ARM64 e roda emulado (`platform: linux/amd64`);
  os demais serviços rodam nativos em ARM64.
- Pelo menos 4 GB de memória para o Docker (*Settings → Resources*).
- .NET 10 SDK, apenas para rodar o LoadGen (ou para desenvolver fora dos containers).
  Alternativa: o Dev Container abaixo, que já traz tudo.

### Dev Container (opcional)

`.devcontainer/` traz um ambiente pronto, nativo em ARM64 no Mac M1: .NET 10 SDK, Docker CLI + Compose
(docker-outside-of-docker), Azure CLI, AWS CLI e GitHub CLI. No VS Code, com a extensão *Dev Containers*:
*Command Palette → "Dev Containers: Reopen in Container"*. Na criação ele roda `dotnet restore`.

- O Docker usado lá dentro é o do Mac (pelo socket): `docker compose up` sobe a stack **ao lado** do
  devcontainer, não dentro dele, e `docker compose ps` mostra os mesmos containers.
- Dentro do devcontainer, `localhost` é o próprio devcontainer. Para falar com a stack use
  `host.docker.internal`, por exemplo:
  `dotnet run --project tools/LoadGen -- --url http://host.docker.internal:8080`.
  No navegador do Mac continua `http://localhost:8080` e `http://localhost:15672`.

## Como subir

```bash
cd deploy/compose
cp .env.example .env      # uma vez; troque as senhas (o .env não vai para o git)
docker compose up --build
```

A ordem de subida é automática, via healthchecks:

```
sqlserver (healthy) ─┐
                     ├─> api (healthy = /health/ready 200) ──> worker
rabbitmq  (healthy) ─┘
```

Na primeira vez o SQL Server leva de 30 a 90 s (emulação). Acompanhe com `docker compose ps`:
todos devem ficar `healthy`, exceto o `worker`, que não expõe HTTP e fica só `Up`.

| Endereço | O quê |
|---|---|
| http://localhost:8080 | Autorizador.Api |
| http://localhost:15672 | RabbitMQ Management (usuário/senha do `.env`) |
| `localhost,1433` | SQL Server (usuário `sa`, senha do `.env`) |

Para parar: `docker compose down`. Para apagar também os dados (banco e filas): `docker compose down -v`.

## Usando a API

```bash
# Criar (202). Repetir com a mesma idempotencyKey devolve o mesmo id.
# Bandeiras aceitas: Orbita, Cometa, Nebula, Aurora (outra qualquer → 400).
curl -i -X POST http://localhost:8080/autorizacoes -H 'Content-Type: application/json' -d '{
  "terminalId": 7, "valor": 123.45, "bandeira": "Orbita",
  "cartaoToken": "3f2c1a9e-8b7d-4c6e-9f10-1a2b3c4d5e6f", "idempotencyKey": "pedido-001"
}'

# Consultar: em geral já vem "Aprovada" ou "Negada", porque o Worker responde em milissegundos.
curl http://localhost:8080/autorizacoes/<autorizacaoId>

# Finalizar manualmente (o Worker faz isso sozinho). Aprovada exige codigo "00";
# Negada exige "05" (não autorizada), "14" (cartão inválido) ou "51" (saldo insuficiente).
curl -i -X POST http://localhost:8080/autorizacoes/<autorizacaoId>/confirmacao \
  -H 'Content-Type: application/json' -d '{"resultado": "Negada", "codigo": "51"}'
```

- Repetir a finalização com o **mesmo** resultado devolve 200 sem efeito (idempotente).
- Com resultado **diferente** do já gravado: 409, e a API registra um warning. O primeiro resultado vale.

Campos fora do contrato (por exemplo `"pan"`) são rejeitados com 400.

### Health checks

| Endpoint | Verifica | Uso |
|---|---|---|
| `GET /health/live` | Só se o processo responde HTTP | liveness: se falhar, reinicie o container |
| `GET /health/ready` | SQL Server (`SELECT 1`, timeout 3 s) e conexão com o RabbitMQ | readiness: pode receber tráfego? 200 ou 503 |

O `/health/ready` responde um JSON com o estado de cada dependência. Para ver o 503:
`docker compose stop rabbitmq`, consulte o ready, depois `docker compose start rabbitmq`.
A API reconecta sozinha em alguns segundos.

## Como gerar carga

Com a stack no ar, a partir da raiz do repositório:

```bash
dotnet run --project tools/LoadGen -- --tps 50 --terminais 50 --duracao 30
```

| Opção | Padrão | Descrição |
|---|---|---|
| `--tps <n>` | 10 | transações por segundo |
| `--terminais <m>` | 50 | sorteia o `terminalId` entre 1 e m |
| `--duracao <seg>` | até Ctrl+C | tempo de execução |
| `--url <url>` | `http://localhost:8080` | URL da API |
| `--concorrencia <n>` | 100 | máximo de requisições em andamento |
| `--cenario <nome>` | `uniforme` | mix de bandeiras pronto (tabela abaixo) |
| `--mix <B=peso,...>` | — | mix próprio, ex.: `Orbita=50,Cometa=50`; sobrescreve o do cenário |
| `--bandeiras-invalidas <f>` | 0 | fração 0..1 enviada com bandeira fora da lista (`Pulsar`, `Quasar`), que a API recusa com 400 |

| Cenário | Orbita | Cometa | Nebula | Aurora |
|---|---|---|---|---|
| `uniforme` | 25% | 25% | 25% | 25% |
| `concentrado` | 60% | 25% | 10% | 5% |
| `so-orbita` | 100% | — | — | — |

```bash
# Mix concentrado, com 10% de bandeiras inválidas (devem aparecer como 4xx)
dotnet run --project tools/LoadGen -- --cenario concentrado --bandeiras-invalidas 0.1 --tps 20 --duracao 30
```

A cada segundo o LoadGen imprime quantas requisições terminaram, por classe de status (2xx, 4xx, 5xx,
falhas de rede), e a latência p50/p95/p99. No fim imprime um resumo e quantas foram enviadas por bandeira.
Se a API não acompanhar, "concluídas" fica abaixo do `--tps`.

A **taxa de negadas não é do LoadGen**: quem decide é o emissor simulado no Worker (`LAB_TAXA_NEGADA`,
ver "Detalhes do Worker"). Uma negada é um 202 normal no POST; o resultado aparece depois, no GET.

Use `--terminais` dentro da faixa `TERMINAIS` do Worker. Mensagens para terminais sem fila são
descartadas pelo RabbitMQ e a autorização fica Pendente.

## Chaos: como ligar cada flag

As flags são variáveis de ambiente lidas no startup. Para ligar uma, recrie o serviço passando a
variável (ou coloque-a no `.env`). Para desligar, recrie sem ela. Todos os comandos rodam em `deploy/compose`.

| Variável | Serviço | Padrão | Efeito |
|---|---|---|---|
| `CHAOS_SQL_DELAY_MS` | api | 0 | atraso (ms) dentro de cada query de negócio (`WAITFOR DELAY`), de 0 a 29999 |
| `CHAOS_ERROR_RATE` | api | 0 | fração 0..1 de requisições que recebem 500 |
| `CHAOS_WORKER_PAUSED` | worker | false | declara as filas mas não consome |

### `CHAOS_SQL_DELAY_MS`: banco lento

```bash
CHAOS_SQL_DELAY_MS=200 docker compose up -d api
```

- O `POST /autorizacoes` faz 3 queries, então fica ~600 ms mais lento. Veja o p50 no LoadGen.
- O atraso é um `WAITFOR DELAY` prefixado em cada query do repositório: a espera acontece no
  servidor e aparece na duração do span de SQL (Tópico 1), com o `WAITFOR` visível no `db.query.text`.
- O health check **não** sofre o atraso: o `SELECT 1` do `/health/ready` continua rápido, mesmo com
  valores altos. A lentidão do banco fica visível nos traces, e não na readiness do container.

### `CHAOS_ERROR_RATE`: API instável

```bash
CHAOS_ERROR_RATE=0.3 docker compose up -d api      # use ponto decimal
```

- ~30% das requisições recebem `500` (problem details "Erro simulado"), **antes** de chegar ao endpoint:
  nada é gravado nem publicado. `/health/*` não é afetado.
- O LoadGen mostra os 5xx. O Worker trata 500 como falha transitória e devolve a mensagem para a fila
  (até 5 tentativas). Com taxas altas, algumas mensagens esgotam as tentativas, vão para a
  `terminais.dlq` e a autorização fica Pendente (com 0.3, a chance é 0,3⁵ ≈ 0,24% por mensagem).

### `CHAOS_WORKER_PAUSED`: terminais parados

```bash
CHAOS_WORKER_PAUSED=true docker compose up -d worker
dotnet run --project ../../tools/LoadGen -- --tps 100 --duracao 20
```

- As filas `terminal.*` enchem (veja *Queues* na UI do RabbitMQ) e as autorizações ficam Pendente.
- Volte ao normal com `docker compose up -d worker` e veja as filas esvaziarem.

## Detalhes do Worker

| Variável | Padrão | Descrição |
|---|---|---|
| `TERMINAIS` | `1-50` | filas consumidas; faixa e/ou lista, ex.: `1-10`, `1,2,10-12` |
| `PREFETCH` | 10 | mensagens entregues e ainda sem ack, por terminal |
| `LAB_TAXA_NEGADA` | 0.1 no Compose (0 fora dele) | fração 0..1 negada pelo emissor simulado |

- Filas **quorum** `terminal.{id}`, com dead letter exchange `terminais.dlx` → fila `terminais.dlq`.
- Um canal por terminal: cada terminal processa uma transação por vez; terminais rodam em paralelo.
- **Emissor simulado**: a decisão (aprovada/negada e o código) é **determinística por autorizacaoId**
  (hash SHA-256 do id comparado com `LAB_TAXA_NEGADA`). Uma reentrega sempre manda o mesmo resultado,
  então um retry depois de timeout nunca gera 409.
- Resultado da confirmação na API:
  - **2xx** → ack.
  - **4xx** (inclui 409 de resultado conflitante) → nack sem requeue, a mensagem vai para a DLQ.
  - **5xx, timeout ou API fora** → espera 1 s e devolve à fila; após 5 tentativas, vai para a DLQ.
  No RabbitMQ 4.x um nack com requeue não conta para o `x-delivery-limit`, por isso o Worker
  conta as tentativas pelo header `x-acquired-count`.
- **Shutdown gracioso**: ao receber SIGTERM (`docker compose stop worker`), para de consumir, termina as
  mensagens em voo (até 25 s) e fecha canais e conexão. O que foi entregue e não processado volta para a fila.
  O Compose espera 30 s (`stop_grace_period`) antes do SIGKILL.

Para inspecionar a DLQ: UI do RabbitMQ → *Queues* → `terminais.dlq` → *Get messages*.
O header `x-first-death-reason` diz por que a mensagem foi parar lá.

## Observabilidade (Tópico 1)

API e Worker usam o SDK do OpenTelemetry (projeto `src/Lab.Telemetria`) para traces, métricas e logs.
O exporter OTLP só liga quando `OTEL_EXPORTER_OTLP_ENDPOINT` está definido. Sem ele, o Lab sobe como
antes, sem erro de exporter. Para ver a telemetria, suba com o override do **Aspire Dashboard**:

```bash
cd deploy/compose
docker compose -f docker-compose.yml -f compose.aspire.yml up -d --build
```

Abra http://localhost:18888. A UI fica só no localhost e sem login; a porta OTLP (18889) não é publicada no host.
O dashboard guarda tudo **em memória**: recriar o container apaga traces, logs e métricas.

### Variáveis `OTEL_*` (definidas em `compose.aspire.yml`)

| Variável | Valor no Lab |
|---|---|
| `OTEL_SERVICE_NAME` | `autorizador-api` / `terminal-worker` |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | `http://aspire-dashboard:18889` |
| `OTEL_EXPORTER_OTLP_PROTOCOL` | `grpc` |
| `OTEL_RESOURCE_ATTRIBUTES` | `deployment.environment.name=lab` |
| `OTEL_METRIC_EXPORT_INTERVAL` | `10000` (10 s; o padrão do SDK é 60 s) |
| `OTEL_DOTNET_EXPERIMENTAL_OTLP_EMIT_EVENT_LOG_ATTRIBUTES` | `true`: exporta o EventId dos logs (ver "Logs") |

### O que olhar no Aspire

- **Traces**: um `POST /autorizacoes` gera **um único trace**, que atravessa a fila do RabbitMQ:
  ```
  POST /autorizacoes/                          autorizador-api
  └ autorizacao.criar
    ├ SELECT / INSERT / UPDATE                 (SqlClient)
    └ publish terminais                        Producer, routing_key=terminal.7
      └ process terminal.{id}                  Consumer, terminal-worker
        └ POST (HttpClient) → POST /autorizacoes/{id}/confirmacao
          └ autorizacao.confirmar
            ├ UPDATE
            └ publish terminais                routing_key=confirmacao.7 (sem consumidor, ver abaixo)
  ```
  Abra o trace e clique num span para ver os atributos e os eventos `exception`, à direita.
- **Structured logs**: os logs com propriedades (`AutorizacaoId`, `TerminalId`) e o trace-id.
  Dá para filtrar por propriedade (ou por `logrecord.event.id`, ver "Logs") ou ir do log para o trace.
- **Metrics**: escolha o recurso no seletor. As métricas saem a cada 10 s (`OTEL_METRIC_EXPORT_INTERVAL`).
  Os meters são `PaymentsLab` (negócio, abaixo), `Microsoft.AspNetCore.Hosting` (`http.server.request.duration`),
  `System.Net.Http` e `System.Runtime`.

`/health/*` fica fora dos traces: o healthcheck do Compose geraria um trace a cada 10 s.

### Spans próprios (ActivitySource `PaymentsLab`)

| Span | Tipo | Atributos |
|---|---|---|
| `autorizacao.criar` | Internal | `autorizacao.id`, `terminal.id`, `autorizacao.bandeira`, `autorizacao.idempotente` |
| `autorizacao.confirmar` | Internal | `autorizacao.id`, `terminal.id`, `autorizacao.resultado`, `autorizacao.codigo_resposta`, `autorizacao.ja_finalizada` (ou `autorizacao.encontrada=false`); o 409 fica com status Error |
| `publish terminais` | Producer | `messaging.system=rabbitmq`, `messaging.operation.type=send`, `messaging.operation.name=publish`, `messaging.destination.name=terminais`, `messaging.rabbitmq.destination.routing_key`, `messaging.message.id` |
| `process terminal.{id}` | Consumer | `messaging.operation.type=process`, `messaging.destination.template=terminal.{id}`, `messaging.destination.name` (fila real), `messaging.rabbitmq.message.delivery_tag`, `messaging.message.id`, `lab.tentativa`, `lab.desfecho` (`ack`, `requeue`, `dlq` ou `abortado`), `lab.tempo_na_fila_ms`, `autorizacao.resultado` |

- O nome do span de consumo é o **template** `process terminal.{id}`, igual para todos os terminais,
  para manter a cardinalidade baixa. O terminal real fica só em atributo.
- **Falhas**: o publish com confirm recusado e o process com requeue ou DLQ registram a exceção no span
  (`Activity.AddException`, evento `exception`) e ficam com status Error. Quando a falha é uma resposta
  HTTP (ex.: 500), a exceção é descritiva, por exemplo "API respondeu 500 na confirmação.".
- **Requeue** aparece como vários spans `process` no mesmo trace, com `lab.tentativa` 1, 2, 3…
- **O que nunca vai para a telemetria:** PAN, `cartaoToken` e `valor` não entram em spans, métricas, baggage ou logs.
  Os logs usam message templates e nunca o request inteiro. O SqlClient registra o SQL parametrizado (`@CartaoToken`),
  nunca os valores.

### Logs (`[LoggerMessage]`)

Os logs do caminho quente, que rodam uma vez por requisição ou por mensagem, usam o **source generator** do
`Microsoft.Extensions.Logging`. Estão em `src/Autorizador.Api/Infra/Log.cs` e `src/Terminal.Worker/Infra/Log.cs`:

```csharp
[LoggerMessage(EventId = 1000, Level = LogLevel.Information,
    Message = "Autorização {AutorizacaoId} publicada para terminal {TerminalId}")]
public static partial void AutorizacaoPublicada(this ILogger logger, Guid autorizacaoId, int terminalId);

logger.AutorizacaoPublicada(autorizacao.Id, autorizacao.TerminalId); // no endpoint
```

O compilador gera o corpo do método. O que se ganha em relação a `logger.LogInformation("...", a, b)`:

- **Template validado no build:** um placeholder sem parâmetro, ou o contrário, vira erro de compilação, e não um log torto em produção.
- **Menos custo por chamada:**
  - o template é analisado uma vez, não a cada log;
  - os argumentos não viram `object[]` (sem boxing de `Guid`/`int`);
  - o nível é checado antes de qualquer trabalho.
- **EventId estável** por tipo de evento: dá para filtrar "todos os conflitos de finalização" sem depender do texto da mensagem.
- **Continua sendo `ILogger`:** as propriedades (`AutorizacaoId`, `TerminalId`, ...), o trace-id e o envio por OTLP não mudam.

| EventId | Serviço | Nível | Evento |
|---|---|---|---|
| 1000 | API | Information | autorização publicada para o terminal |
| 1001 | API | Information | autorização finalizada (Aprovada/Negada) |
| 1002 | API | Warning | conflito ao finalizar (409) |
| 2000 | Worker | Information | autorização finalizada pelo terminal |
| 2001 | Worker | Warning | API respondeu 4xx: descartando (DLQ) |
| 2002 | Worker | Warning | API respondeu 5xx/408/429: vai tentar de novo |
| 2003 | Worker | Warning | falha de HTTP ao chamar a API |
| 2004 | Worker | Warning | timeout chamando a API |
| 2005 | Worker | Warning | tentativas esgotadas: DLQ |
| 2006 | Worker | Warning | mensagem com JSON inválido: descartando |
| 2007 | Worker | Warning | mensagem sem autorizacaoId: descartando |
| 2008 | Worker | Error | erro inesperado no processamento (com exceção) |
| 2009 | Worker | Error | falha ao devolver a mensagem (nack) |

- **Faixas:** API 1000–1099; Worker 2000–2099.
- **Logs que continuam com `LogInformation`/`LogWarning`:** os de startup e shutdown (chaos ativo, conectado ao RabbitMQ,
  consumindo, pausado, parando, Retry). Rodam uma vez e não ganham nada com o gerador. Um build com
  `-p:AnalysisMode=All` aponta CA1848 só nesses pontos.
- **EventId no Aspire:** o exporter OTLP do .NET 1.21 **não envia o EventId por padrão**. Com
  `OTEL_DOTNET_EXPERIMENTAL_OTLP_EMIT_EVENT_LOG_ATTRIBUTES=true` (no `compose.aspire.yml`), ele vira o atributo
  `logrecord.event.id`, que dá para filtrar em Structured logs. Logs do próprio ASP.NET Core também têm EventId
  (ex.: 14 = "Now listening on").
  - A opção está marcada como experimental no SDK: o nome e o formato podem mudar numa versão futura.

### Propagação pelo RabbitMQ

O contexto não atravessa a fila sozinho. O publish grava `traceparent` (e `tracestate`) nos headers AMQP,
e o Worker lê esses headers para criar o span `process` como filho do `publish`
(`src/Lab.Telemetria/PropagacaoRabbitMq.cs`). A propagação usa só o `TraceContextPropagator`, nunca baggage.
O header continua na mensagem quando ela vai para a `terminais.dlq`: dá para achar o trace de uma mensagem
morta pelo trace-id do `traceparent` (2º campo).

### Tempo na fila (`lab.tempo_na_fila_ms`)

O publish grava o header `lab-publicado-em` (Unix ms). O span `process` registra
`lab.tempo_na_fila_ms = agora − lab-publicado-em`.

- **Só cobre mensagens consumidas.** Uma mensagem que nunca é consumida (Worker parado, fila sem
  consumidor, descartada pelo broker) não gera span `process`, então o tempo dela na fila não aparece em lugar
  nenhum. Para isso valem as métricas do broker, como profundidade da fila e idade da mensagem mais antiga (Semana 6).
- Em **reentregas** (requeue), o header é o mesmo, então o valor inclui as tentativas anteriores:
  é o tempo desde o publish, e não desde a última volta à fila.
- Usa os relógios de dois processos (API e Worker). No Compose eles compartilham o relógio do host;
  valores negativos, de diferença de relógio, viram 0.
- O mesmo valor vira o histograma `paymentslab.mensagens.tempo_na_fila` (em segundos), com as mesmas ressalvas.

### Métricas de negócio (Meter `PaymentsLab`)

Os instrumentos são criados via `IMeterFactory`, em `MetricasAutorizacao` (API) e `MetricasWorker` (Worker).

| Instrumento | Tipo / unidade | Atributos | Quando conta |
|---|---|---|---|
| `paymentslab.autorizacoes.recebidas` | Counter `{autorizacao}` | `autorizacao.bandeira` | só quando o POST cria a autorização. O replay idempotente e o 400 não contam |
| `paymentslab.autorizacoes.finalizadas` | Counter `{autorizacao}` | `autorizacao.bandeira`, `autorizacao.resultado` | só quando ela passa de Pendente para Aprovada ou Negada. Confirmação repetida (200) e 409 não contam |
| `paymentslab.autorizacao.tempo_ate_confirmacao` | Histogram `s` | `autorizacao.resultado` | junto com `finalizadas`: `FinalizadaEm − CriadaEm` |
| `paymentslab.mensagens.tempo_na_fila` | Histogram `s` | `messaging.destination.template` | a cada entrega ao Worker, inclusive reentregas |
| `paymentslab.worker.mensagens` | Counter `{mensagem}` | `lab.desfecho`, `messaging.destination.template` | depois do ack ou nack de cada entrega |

**Valores possíveis dos atributos:**

| Atributo | Valores |
|---|---|
| `autorizacao.bandeira` | `orbita`, `cometa`, `nebula`, `aurora`, `outra` |
| `autorizacao.resultado` | `aprovada`, `negada` |
| `lab.desfecho` | `ack`, `requeue`, `dlq`, `abortado` |
| `messaging.destination.template` | `terminal.{id}` |

São no máximo 10 séries em `finalizadas`.

- **Nada de `terminal.id`** (nem `autorizacao.id`, `valor` ou `cartaoToken`) em métrica. Cada valor distinto
  de um atributo cria uma série nova, que ocupa memória no SDK e no backend. Com 50 terminais × 5 bandeiras
  × 2 resultados seriam 500 séries só nesse counter. O terminal fica no trace, onde é barato.
  - Pelo mesmo motivo, a fila vai como template (`terminal.{id}`) e não como `terminal.17`.
- **Bandeira normalizada:** a API já recusa bandeira fora da lista (400). Mesmo assim, a camada de métricas
  converte qualquer valor desconhecido em `outra` (`Bandeiras.ParaMetrica`). Assim o atributo nunca passa
  de 5 valores, mesmo se a validação mudar.
- **Erro técnico não é resultado.**
  - Uma negada é um resultado de negócio, nunca um erro.
  - Falhas da API (ex.: `CHAOS_ERROR_RATE`) aparecem em `http.server.request.duration`, com `http.response.status_code=500` e `error.type`.
  - No Worker, aparecem em `paymentslab.worker.mensagens{lab.desfecho=requeue|dlq}`.
  - A causa fica no trace (evento `exception`), não em atributo de métrica.
- **Buckets em segundos:** os buckets padrão dos histogramas do SDK (0, 5, 10, 25 … 10000) foram pensados para
  milissegundos. Em segundos, quase tudo cairia no primeiro bucket. Uma View em `src/Lab.Telemetria`
  aplica a todo histograma do meter `PaymentsLab` com unidade `s` os buckets
  `0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 10, 30, 60, 120, 300` (5 ms a 5 min). Assim cabem tanto
  o caminho normal (milissegundos) quanto o Worker parado (dezenas de segundos).
- **Counters são cumulativos por processo:** reiniciar a API ou o Worker zera a contagem daquele processo.
  O Aspire mostra a série desde o início dela.

### Por que não `terminal.id` em métrica (experimento da Semana 2)

Um experimento temporário, já removido do código, quebrou a regra de propósito. Era um counter
`paymentslab.experimento.por_terminal` com o atributo `terminal.id`, incrementado a cada autorização nova.
As medições foram feitas na API, a cada exportação de 10 s.

| Rodada | Carga (LoadGen) | Terminais distintos | Séries | Overflow aparece | Medições no overflow |
|---|---|---|---|---|---|
| A: View com `CardinalityLimit = 100` | `--terminais 300 --tps 10 --duracao 60` | 269 | 100 + 1 de overflow | ~30 s | 316 de 599 (53%) |
| B: limite padrão do SDK (2000) | `--terminais 5000 --tps 50 --duracao 120` | 3557 | 2000 + 1 de overflow | ~60 s | 2090 de 5999 (35%) |

Uma rodada de controle teve a mesma carga da B, com o instrumento descartado por uma View `Drop`:

| Medida | B (2000 séries) | Controle (0 séries) |
|---|---|---|
| Pontos exportados por ciclo (toda a API) | 2043 | 44 |
| Volume por ciclo (JSON no Collector) | 344 KB | 13 KB |
| `dotnet.process.memory.working_set` no fim | 170,6 MB | 170,5 MB |

**Conclusões:**
- **O SDK se protege.** Passado o limite (2000 por métrica, por padrão), as combinações novas vão para uma única série
  `otel.metric.overflow=true`. No .NET 1.21, esse ponto vem **a mais** (limite + 1). A memória do processo ficou
  igual à do controle.
- **O custo aparece na exportação e no backend.**
  - Um único atributo de alta cardinalidade multiplicou por 46 os pontos de cada ciclo de 10 s.
  - Com temporalidade cumulativa, as séries só somem quando o processo reinicia.
  - Com várias instâncias, multiplica de novo.
- **O overflow destrói a informação que se queria.** Quem ganha série é quem chegou primeiro, e o resto vira um
  balde sem identidade. A métrica nem responde "qual terminal está ruim?". Se `otel.metric.overflow` aparece
  num dashboard, é bug de instrumentação.
- **Regra:** atributo de métrica só com um conjunto pequeno e fechado de valores, normalizado na borda. Identidade
  de entidade (terminal, autorização, cartão) vai para o trace e o log.

### Limitação conhecida: confirmação sem consumidor

`AutorizacaoConfirmada` é publicada com routing key `confirmacao.{terminalId}`, mas **nenhuma fila está
ligada** a esse routing key. O broker descarta a mensagem em silêncio, **por design, por enquanto**.
No trace, o último `publish terminais` não tem `process` filho. Um publish sem consumidor é
**indistinguível de uma mensagem perdida** olhando só o trace. A detecção disso fica para as métricas do
broker (mensagens publicadas sem rota, Semana 6).

## Collector gateway (Tópico 1, Semana 3)

Um **OpenTelemetry Collector contrib** (`otel/opentelemetry-collector-contrib:0.166.0`, multi-arch) fica entre
as apps e o backend como **gateway único**. As apps mandam OTLP para ele, e ele filtra, mascara e repassa ao
Aspire. O backend pode ser trocado sem mexer nas apps: é só configuração do gateway. Ficam fora do Lab o agent
por nó e o tail sampling.

```bash
cd deploy/compose
export COMPOSE_FILE=docker-compose.yml:compose.aspire.yml:compose.collector.yml
docker compose up -d --build
```

- **Ordem dos arquivos:** o `compose.collector.yml` vem **depois** do `compose.aspire.yml`, porque troca o
  `OTEL_EXPORTER_OTLP_ENDPOINT` das apps para `http://otel-collector:4317`.
- **`COMPOSE_FILE`:** com ele exportado, `logs`, `stop`, `start` e `ps` enxergam o `otel-collector`. Sem ele,
  qualquer comando dá `no such service: otel-collector`.
- **Sem o terceiro arquivo,** as apps voltam a exportar direto para o Aspire.
- **Portas:**
  - o OTLP (4317/4318) não é publicado no host, só a rede do Compose alcança;
  - as métricas internas ficam só em `127.0.0.1:8888`.
- **As apps não dependem do gateway** (sem `depends_on`): se ele cair, elas continuam atendendo.

Config: `deploy/compose/observability/collector-gateway.yaml`.

### Pipeline

```
traces, logs:  memory_limiter → filter/ruido → transform/pan → redaction → batch → otlp_grpc/aspire
métricas:      memory_limiter → filter/ruido →                 redaction → batch → otlp_grpc/aspire
```

| Processor | Papel | Por que nessa posição |
|---|---|---|
| `memory_limiter` | recusa dados (o SDK recebe erro e tenta de novo) antes de o container estourar o `mem_limit` (256 MB) | primeiro: protege tudo o que vem depois |
| `filter/ruido` | descarta as métricas com `http.route` `/health*` e, por defesa, spans de `/health` | antes da redação: não gasta regex/Luhn com o que vai para o lixo |
| `transform/pan` | camada 2 da redação: mascara PAN válido (Luhn) em campos de texto livre | antes da allowlist: só sobra mascarar o que vai ficar |
| `redaction` | allowlist de chaves de atributo: o que não estiver na lista é removido | depois do transform, antes do batch |
| `batch` | agrupa antes de exportar | último: menos chamadas ao backend |

**O ruído foi medido antes de filtrar** (2 min com o Lab parado). Não chegou nenhum trace e nenhum log, porque o
SDK já não cria spans de `/health`. O ruído real eram duas séries de métrica com `http.route=/health/ready`.

### Redação de PAN em duas camadas

Nenhum PAN pode sair do Lab. Há duas camadas independentes, e cada uma é provada sozinha pelo teste abaixo:

| | Camada 1: SDK (`src/Lab.Telemetria`) | Camada 2: Collector |
|---|---|---|
| Onde | dentro da API e do Worker, antes do exporter | no gateway, antes do backend |
| Detecção | 13 a 19 dígitos, com espaço ou hífen opcional, + Luhn | 13 a 19 dígitos contíguos + `IsValidLuhn` (OTTL) |
| Máscara | 6 + 4, preservando o comprimento (`411111******1111`) | 6 + `******` + 4 |
| Cobre | tags e status de span; evento `exception` (via `RegistrarFalha`); atributos, mensagem, corpo e exceção de log; **console** (stdout/stderr) | campos de texto livre de span, evento e log; **allowlist** de chaves em todos os sinais |
| Não cobre | escopos de log; eventos `exception` de instrumentações de terceiros | dígitos com separador; 3+ sequências no mesmo campo (só a primeira e a última são avaliadas); stdout |

- **O número que não passa no Luhn sai intacto** nas duas camadas. Mascarar qualquer sequência de dígitos
  destruiria ids, NSU e timestamps. Por isso o `redaction` não usa `blocked_values`.
- **No .NET 10, as tags de um evento de span são imutáveis** depois de criado. Nenhum processor consegue
  mascará-las. Por isso o `RegistrarFalha` monta o evento `exception` já mascarado, em vez de usar `AddException`.
- **A allowlist veio do inventário real**: `teste-redacao.sh` com `INVENTARIO=arquivo`, que grava só os nomes
  das chaves, com o LoadGen rodando. Chave nova legítima precisa entrar na lista. Com `summary: debug`, o item
  mostra `redaction.redacted.keys`/`redaction.redacted.count`.
- **Métricas não passam pelo `transform/pan`**: seus atributos vêm de conjuntos fechados (rota, status, bandeira).

### Teste de redação (`tools/teste-redacao/teste-redacao.sh`)

Usa o PAN público de teste, a única exceção à regra de nunca gerar números de cartão (ver `CLAUDE.md`), num
endpoint que só existe com `LAB_DEBUG_PAN=true`. A flag é ligada só pelo `compose.teste-redacao.yml`.

```bash
tools/teste-redacao/teste-redacao.sh                     # as duas camadas
tools/teste-redacao/teste-redacao.sh --camada sdk        # só a camada 1 (Collector sem redação)
tools/teste-redacao/teste-redacao.sh --camada collector  # só a camada 2 (OTLP cru via curl, sem SDK)
```

- **O que procura:** o PAN na saída do gateway (exporter `file`, depois de todos os processors) e no
  stdout/stderr de `api`, `worker` e `otel-collector`.
- **Quando falha (exit 1):**
  - o PAN aparece em qualquer lugar;
  - o número não-Luhn foi mascarado;
  - a máscara não aparece, porque descartar o sinal não conta como mascarar.
- **No fim, sempre:**
  - recria `api` e `otel-collector` sem o override, o que desliga a flag e descarta os logs do container;
  - apaga o diretório temporário da saída, que fica fora do repo.

### Métricas internas do Collector

Em `http://localhost:8888/metrics`, formato Prometheus. Nesta versão os nomes saem **sem** o sufixo `_total`, e
alguns contadores só aparecem depois do primeiro evento (ex.: `send_failed` só depois de uma falha).

```bash
curl -s localhost:8888/metrics | grep -E '^otelcol_(receiver|exporter|processor_filter)'
```

| Métrica | O que denuncia |
|---|---|
| `otelcol_receiver_accepted_{spans,log_records,metric_points}` | volume que chega das apps. Parado com o LoadGen rodando: as apps não alcançam o gateway |
| `otelcol_receiver_refused_*` | dado recusado na entrada, quase sempre pelo `memory_limiter`. Acima de 0: o gateway está sem memória e as apps vão perder telemetria |
| `otelcol_processor_incoming_items` / `outgoing_items` (por `processor`) | quanto cada processor recebe e entrega; a diferença no `filter/ruido` é o que foi descartado |
| `otelcol_processor_filter_{spans,datapoints}_filtered` | quanto o `filter/ruido` descartou. Subindo sem parar: um ruído novo (ou um filtro largo demais) |
| `otelcol_exporter_sent_{spans,log_records,metric_points}` | o que chegou ao backend. Bem menor que o `accepted`: perda no meio do caminho |
| `otelcol_exporter_send_failed_*` | falha ao enviar ao backend (Aspire fora, rede). Sempre olhar junto com a fila |
| `otelcol_exporter_queue_size` / `queue_capacity` | fila de envio (capacidade 1000 por sinal). Subindo: o backend não dá conta ou caiu. Cheia: começa a perda |
| `otelcol_process_runtime_heap_alloc_bytes` | heap do Go, a memória que o `memory_limiter` controla (80% do limite) |
| `otelcol_process_memory_rss` | RSS do processo. **Cuidado:** fica em cerca de 230 MB parado, enquanto o heap fica em cerca de 44 MB e o `docker stats` em cerca de 63 MiB. Provavelmente conta as páginas do binário contrib (imagem de cerca de 490 MB) mapeadas em memória. Para saber se o container está perto do limite, use o heap e o `docker stats` |

### Teste de queda: o que acontece quando o gateway cai

Roteiro: LoadGen a 10 req/s, `docker compose stop otel-collector` por 2 minutos e `start` de novo. A saída do
gateway foi gravada (exporter `file`) para contar, por timestamp, o que chegou da janela da queda. Medido em
2026-12-12.

| O que | Resultado |
|---|---|
| **Apps** | **Não sentiram nada.** `/health/ready` deu 200 nas 26 checagens da janela. O LoadGen não teve erro e manteve a latência de antes (p50 de cerca de 16 ms). As 1210 autorizações criadas na janela foram todas finalizadas pelo Worker (0 pendentes) |
| **Traces** | **Perdidos, 100% da janela.** Nenhum span com início entre a parada e o religamento chegou depois. Eram cerca de 1210 `POST /autorizacoes/`, cerca de 12 mil spans da API e cerca de 2,4 mil do Worker. O primeiro span recebido começou 1 s antes do religamento |
| **Logs** | **Perdidos, 100% da janela** (cerca de 3,6 mil registros) |
| **Métricas** | **Os totais se recuperam.** O primeiro export depois do religamento (7 s depois) trouxe `paymentslab.autorizacoes.recebidas` = 2185; o banco tinha 2184 até aquele segundo. Perde-se só a resolução: não há pontos para os 2 minutos da queda |
| **Logs das apps** | **Silêncio total.** Nenhuma linha no console da API nem do Worker sobre falha de export |

O que isso ensina:
- **O SDK não segura quase nada.** O `BatchExportProcessor` tem fila de 2048 itens, mas continua tentando
  exportar a cada ciclo, e cada lote que falha é descartado. Num fluxo de cerca de 100 spans/s, 2 minutos fora
  zeram a janela. O "buffer" do SDK protege contra soluços de segundos, não contra uma queda.
- **Métricas cumulativas são resilientes; traces e logs não.** O contador é um total desde o início do processo,
  então o próximo export corrige tudo. Span e log são eventos: o que não saiu, não sai mais.
- **A queda do gateway é invisível nas apps.** O exporter OTLP do .NET reporta erros por EventSource, não por
  `ILogger`. Quem denuncia a queda é a **ausência de dados** (`otelcol_receiver_accepted_*` parado) ou o próprio
  Collector fora do ar. Os contadores `otelcol_*` zeram quando ele reinicia.
- **Se a perda não fosse aceitável,** o caminho seria mais de uma réplica do gateway, ou um agent local com fila
  persistente. Os dois estão fora do escopo do Lab.

Medição contaminada depois da janela: o Mac, na bateria, entrou em suspensão por inatividade cerca de 40 s depois
do religamento, e o LoadGen e as VMs pararam junto. A janela da queda e o primeiro minuto depois dela estão
limpos. Para repetir, mantenha o Mac acordado (`caffeinate -i`).

## Problemas comuns

| Sintoma | Causa provável |
|---|---|
| `sqlserver` sai logo após subir | senha fraca em `MSSQL_SA_PASSWORD` (exige maiúscula, minúscula, número e símbolo) |
| SQL Server muito lento ou travando | Rosetta desligado no Docker Desktop, ou pouca memória |
| `required variable ... is missing` | faltou criar o `.env` (`cp .env.example .env`) |
| Worker loga `PRECONDITION_FAILED` | argumentos das filas mudaram no código; apague as filas `terminal.*` na UI ou rode `docker compose down -v` |
| Autorizações ficando Pendente | Worker pausado, terminal fora de `TERMINAIS`, ou mensagem na DLQ |
| Trace sem spans do `terminal-worker` | API ou Worker rodando imagem antiga: `up -d --build api worker` com o override |
| Metrics vazio no Aspire | recurso não selecionado, ou ainda não passaram os 10 s do primeiro envio (`OTEL_METRIC_EXPORT_INTERVAL`); um instrumento só aparece depois da primeira medição |
| Chaos da API "some" após mexer no Worker | `up -d worker` também reconcilia a `api` (dependência) sem a variável; use `--no-deps` |
| `no such service: otel-collector` | comando rodado sem o `compose.collector.yml`; exporte o `COMPOSE_FILE` (ver "Collector gateway") |
| Atributo novo some no caminho até o Aspire | chave fora da allowlist do `redaction` (`collector-gateway.yaml`); confira `redaction.redacted.keys` no item |

## Fora do escopo (por enquanto)

Testes, CI, Kubernetes e Terraform ficam para tópicos futuros da trilha. A única exceção é o teste de
redação de PAN, pedido explicitamente. Na observabilidade, o Elastic entra como backend do Lab nas próximas
semanas do Tópico 1 (ver SPEC-T1.md).
