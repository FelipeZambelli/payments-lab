using Lab.Contracts;

namespace Autorizador.Api.Autorizacoes;

/// <summary>
/// Corpo do POST /autorizacoes. Campos desconhecidos (ex.: "pan") são rejeitados com 400
/// por UnmappedMemberHandling.Disallow, configurado em Program.cs.
/// </summary>
public sealed record CriarAutorizacaoRequest(
    int TerminalId,
    decimal Valor,
    string? Bandeira,
    Guid CartaoToken,
    string? IdempotencyKey)
{
    public Dictionary<string, string[]> Validar()
    {
        var erros = new Dictionary<string, string[]>();

        if (TerminalId <= 0)
            erros["terminalId"] = ["Deve ser maior que zero."];
        if (Valor <= 0 || decimal.Round(Valor, 2) != Valor)
            erros["valor"] = ["Deve ser maior que zero e ter no máximo 2 casas decimais."];
        if (!Bandeiras.TryCanonica(Bandeira, out _))
            erros["bandeira"] = [$"Bandeira não aceita. Use uma de: {string.Join(", ", Bandeiras.Aceitas)}."];
        if (CartaoToken == Guid.Empty)
            erros["cartaoToken"] = ["Obrigatório (Guid não vazio)."];
        if (string.IsNullOrWhiteSpace(IdempotencyKey) || IdempotencyKey.Length > 100)
            erros["idempotencyKey"] = ["Obrigatória, até 100 caracteres."];

        return erros;
    }
}

public sealed record CriarAutorizacaoResponse(Guid AutorizacaoId);

public sealed record AutorizacaoResponse(
    Guid AutorizacaoId,
    int TerminalId,
    decimal Valor,
    string Bandeira,
    Guid CartaoToken,
    StatusAutorizacao Status,
    DateTimeOffset CriadaEm,
    DateTimeOffset? FinalizadaEm,
    string? CodigoResposta)
{
    public static AutorizacaoResponse De(Autorizacao a) =>
        new(a.Id, a.TerminalId, a.Valor, a.Bandeira, a.CartaoToken, a.Status, a.CriadaEm, a.FinalizadaEm, a.CodigoResposta);
}

public static class FinalizarAutorizacaoValidacao
{
    public static Dictionary<string, string[]> Validar(this FinalizarAutorizacaoRequest? request)
    {
        var erros = new Dictionary<string, string[]>();
        if (request is null)
            erros["corpo"] = ["Obrigatório: {\"resultado\": \"Aprovada|Negada\", \"codigo\": \"..\"}."];
        else if (!Enum.IsDefined(request.Resultado))
            erros["resultado"] = ["Deve ser Aprovada ou Negada."];
        else if (!CodigosResposta.Valido(request.Resultado, request.Codigo))
            erros["codigo"] = [request.Resultado == ResultadoAutorizacao.Aprovada
                ? $"Aprovada exige o código {CodigosResposta.Aprovada}."
                : $"Negada exige um destes códigos: {string.Join(", ", CodigosResposta.Negacoes)}."];
        return erros;
    }
}
