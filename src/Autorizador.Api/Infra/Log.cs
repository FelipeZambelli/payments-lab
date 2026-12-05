using Lab.Contracts;
using Autorizador.Api.Autorizacoes;

namespace Autorizador.Api.Infra;

/// <summary>
/// Logs do caminho quente da API (uma chamada por requisição), gerados em tempo de compilação pelo
/// source generator do Microsoft.Extensions.Logging ([LoggerMessage]).
///
/// Em vez de logger.LogInformation("template", args): o template é validado no build (placeholder sem
/// parâmetro vira erro), não há parse do template nem boxing dos argumentos a cada chamada, e a checagem
/// de nível vem antes de qualquer trabalho. O EventId é estável e filtrável.
///
/// EventIds da API: faixa 1000–1099. Logs de startup (chaos ativo, conexão, Retry) continuam como estão.
/// Nunca recebem valor, cartaoToken ou o request inteiro.
/// </summary>
internal static partial class Log
{
    [LoggerMessage(EventId = 1000, Level = LogLevel.Information,
        Message = "Autorização {AutorizacaoId} publicada para terminal {TerminalId}")]
    public static partial void AutorizacaoPublicada(this ILogger logger, Guid autorizacaoId, int terminalId);

    [LoggerMessage(EventId = 1001, Level = LogLevel.Information,
        Message = "Autorização {AutorizacaoId} finalizada como {Resultado} ({CodigoResposta}) pelo terminal {TerminalId}")]
    public static partial void AutorizacaoFinalizada(
        this ILogger logger, Guid autorizacaoId, ResultadoAutorizacao resultado, string codigoResposta, int terminalId);

    [LoggerMessage(EventId = 1002, Level = LogLevel.Warning,
        Message = "Conflito ao finalizar {AutorizacaoId}: já está {StatusAtual}, terminal enviou {ResultadoRecebido}")]
    public static partial void ConflitoAoFinalizar(
        this ILogger logger, Guid autorizacaoId, StatusAutorizacao statusAtual, ResultadoAutorizacao resultadoRecebido);
}
