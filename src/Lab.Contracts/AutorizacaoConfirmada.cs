namespace Lab.Contracts;

/// <summary>
/// Publicada pela API quando o terminal finaliza a autorização (aprovada ou negada).
/// Routing key "confirmacao.{terminalId}"; sem consumidor por enquanto.
/// </summary>
public sealed record AutorizacaoConfirmada(
    Guid AutorizacaoId,
    int TerminalId,
    ResultadoAutorizacao Resultado,
    string CodigoResposta,
    DateTimeOffset FinalizadaEm);
