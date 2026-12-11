using Lab.Telemetria;

namespace Autorizador.Api.Diagnostico;

/// <summary>
/// Endpoints que injetam de propósito o PAN público de teste na telemetria, para provar que a redação
/// (camada 1 no SDK, camada 2 no Collector) funciona. Usados pelo tools/teste-redacao/teste-redacao.sh.
///
/// Só existem com LAB_DEBUG_PAN=true (desligado por padrão). Sem a flag as rotas nem são mapeadas: 404.
/// É a única exceção à regra de nunca gerar números de cartão (ver CLAUDE.md e SPEC-T1.md).
/// Todo PAN de teste do código fica neste arquivo (e no script), para o allowlist do gitleaks ser por caminho.
/// </summary>
public static partial class DebugPanEndpoints
{
    /// <summary>PAN público de teste. Passa no Luhn: a redação TEM que mascarar (411111******1111).</summary>
    private const string PanTeste = "4111111111111111";

    /// <summary>16 dígitos que NÃO passam no Luhn (não é cartão): a redação tem que deixar intacto.</summary>
    private const string NaoLuhn = "4111111111111112";

    public static bool Habilitado(IConfiguration config) => config.GetValue<bool>("LAB_DEBUG_PAN");

    public static IEndpointRouteBuilder MapDebugPan(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup("/debug/pan");
        grupo.MapPost("/", Injetar);
        grupo.MapPost("/nao-tratada", LancarNaoTratada);
        return app;
    }

    /// <summary>
    /// Injeta o PAN (e o número não-Luhn) em: atributo de span com chave conhecida (error.type) e desconhecida
    /// (lab.debug.texto), mensagem de exceção registrada no span (evento "exception" + status description) e
    /// log (propriedade do template, texto formatado e exceção). Responde 200 sem PAN no corpo.
    /// </summary>
    private static IResult Injetar(ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("DebugPan");
        var texto = $"cartao {PanTeste} referencia {NaoLuhn}";

        using var span = Telemetria.Fonte.StartActivity("debug.pan");
        span?.SetTag("lab.debug.texto", texto);
        span?.SetTag("error.type", texto);

        var falha = new InvalidOperationException($"Falha de debug com {texto}");
        span.RegistrarFalha(falha);

        logger.PanInjetado(PanTeste, NaoLuhn);
        logger.FalhaComPan(falha, texto);

        return TypedResults.Ok(new { injetado = true });
    }

    /// <summary>
    /// Exceção não tratada com o PAN na mensagem: passa pelo UseExceptionHandler, que loga a exceção
    /// (console + OTLP) e responde 500 (ProblemDetails, sem a mensagem).
    /// </summary>
    private static IResult LancarNaoTratada() =>
        throw new InvalidOperationException($"Falha nao tratada de debug com cartao {PanTeste} referencia {NaoLuhn}");

    // EventIds de debug: 1090–1099 (fim da faixa da API).
    [LoggerMessage(EventId = 1090, Level = LogLevel.Warning,
        Message = "Debug PAN: cartao {Cartao}, referencia {Referencia}")]
    private static partial void PanInjetado(this ILogger logger, string cartao, string referencia);

    [LoggerMessage(EventId = 1091, Level = LogLevel.Error,
        Message = "Debug PAN: falha registrada ({Texto})")]
    private static partial void FalhaComPan(this ILogger logger, Exception ex, string texto);
}
