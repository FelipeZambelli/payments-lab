using Lab.Contracts;

namespace Terminal.Worker.Infra;

/// <summary>
/// Logs do caminho quente do Worker (uma chamada por mensagem), gerados em tempo de compilação pelo
/// source generator do Microsoft.Extensions.Logging ([LoggerMessage]).
///
/// Ganho sobre logger.LogWarning("template", args): template validado no build, sem parse do template
/// nem boxing dos argumentos a cada chamada, checagem de nível antes de qualquer trabalho e EventId
/// estável para filtrar.
///
/// EventIds do Worker: faixa 2000–2099. Logs de startup/shutdown (consumindo, pausado, parando, Retry)
/// continuam como estão: rodam uma vez e não ganham nada com o gerador.
/// </summary>
internal static partial class Log
{
    [LoggerMessage(EventId = 2000, Level = LogLevel.Information,
        Message = "Terminal {TerminalId}: autorização {AutorizacaoId} finalizada como {Resultado} ({CodigoResposta}).")]
    public static partial void AutorizacaoFinalizada(
        this ILogger logger, int terminalId, Guid autorizacaoId, ResultadoAutorizacao resultado, string codigoResposta);

    [LoggerMessage(EventId = 2001, Level = LogLevel.Warning,
        Message = "Terminal {TerminalId}: API respondeu {Status} para {AutorizacaoId}; descartando.")]
    public static partial void ApiRecusouDescartando(this ILogger logger, int terminalId, int status, Guid autorizacaoId);

    [LoggerMessage(EventId = 2002, Level = LogLevel.Warning,
        Message = "Terminal {TerminalId}: API respondeu {Status} para {AutorizacaoId}; vai tentar de novo.")]
    public static partial void ApiFalhouTentandoDeNovo(this ILogger logger, int terminalId, int status, Guid autorizacaoId);

    [LoggerMessage(EventId = 2003, Level = LogLevel.Warning,
        Message = "Terminal {TerminalId}: falha ao chamar a API para {AutorizacaoId} ({Erro}); vai tentar de novo.")]
    public static partial void FalhaHttp(this ILogger logger, int terminalId, Guid autorizacaoId, string erro);

    [LoggerMessage(EventId = 2004, Level = LogLevel.Warning,
        Message = "Terminal {TerminalId}: timeout chamando a API para {AutorizacaoId}; vai tentar de novo.")]
    public static partial void TimeoutApi(this ILogger logger, int terminalId, Guid autorizacaoId);

    [LoggerMessage(EventId = 2005, Level = LogLevel.Warning,
        Message = "Terminal {TerminalId}: {MaxTentativas} tentativas esgotadas; mensagem vai para a DLQ.")]
    public static partial void TentativasEsgotadas(this ILogger logger, int terminalId, int maxTentativas);

    [LoggerMessage(EventId = 2006, Level = LogLevel.Warning,
        Message = "Terminal {TerminalId}: mensagem com JSON inválido ({Erro}); descartando.")]
    public static partial void JsonInvalido(this ILogger logger, int terminalId, string erro);

    [LoggerMessage(EventId = 2007, Level = LogLevel.Warning,
        Message = "Terminal {TerminalId}: mensagem sem autorizacaoId; descartando.")]
    public static partial void SemAutorizacaoId(this ILogger logger, int terminalId);

    /// <summary>A exceção vai como primeiro parâmetro do tipo Exception: o gerador a liga ao log (não ao template).</summary>
    [LoggerMessage(EventId = 2008, Level = LogLevel.Error,
        Message = "Terminal {TerminalId}: erro inesperado; devolvendo a mensagem para a fila.")]
    public static partial void ErroInesperado(this ILogger logger, Exception ex, int terminalId);

    [LoggerMessage(EventId = 2009, Level = LogLevel.Error,
        Message = "Terminal {TerminalId}: falha ao devolver a mensagem.")]
    public static partial void FalhaAoDevolver(this ILogger logger, Exception ex, int terminalId);
}
