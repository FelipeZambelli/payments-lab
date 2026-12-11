# Instruções para o assistente de código

- A especificação do projeto está em SPEC.md; o tópico atual (observabilidade) está em SPEC-T1.md.
  Siga os dois; em caso de dúvida, pergunte antes de inventar.
- SPEC-T1.md libera OpenTelemetry e define regras de telemetria (nada de PAN, cartaoToken ou valor em
  spans, métricas ou baggage; logs com message templates) e a estrutura de pastas por semana
  (criar cada pasta só na semana em que for usada).
- Respeite a seção "Não fazer" do SPEC.md: nada de testes, CI, Kubernetes ou Terraform até ser pedido.
  Exceção pedida explicitamente (Tópico 1, Semana 3): o script de teste automatizado de redação de PAN.
- Nunca aceite, gere ou armazene números de cartão (PAN). Use apenas cartaoToken (Guid).
  Única exceção: o PAN público de teste 4111111111111111, usado só no endpoint de debug (ativo apenas com
  LAB_DEBUG_PAN=true, desligado por padrão) e no teste automatizado de redação.
  - Caso negativo do teste: 4111111111111112, 16 dígitos que NÃO passam no Luhn (não é cartão), para provar
    que a máscara não pega qualquer sequência de dígitos.
  - O PAN de teste nunca aparece em seeds, fixtures de banco, logs versionados, README com saída real ou
    mensagens de commit.
  - Allowlist do gitleaks só por caminho: o arquivo do teste de redação (e o do endpoint de debug, se
    necessário). Nunca por padrão de regex global.
- Repositório público: nenhum segredo em código, nenhuma referência a empresas ou clientes reais.
- Trabalhe em etapas pequenas; ao fim de cada etapa, diga como testar manualmente.
- Ambiente: macOS Apple Silicon; SQL Server roda como linux/amd64 via Rosetta. Imagens amd64 só onde
  não houver alternativa ARM64, sempre com `platform` explícito.
