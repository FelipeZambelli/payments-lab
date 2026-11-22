using System.Text.Json.Serialization;

namespace Lab.Contracts;

/// <summary>Resposta (simulada) do emissor, decidida pelo terminal.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ResultadoAutorizacao>))]
public enum ResultadoAutorizacao
{
    Aprovada,
    Negada,
}

/// <summary>Códigos de resposta fictícios, no estilo ISO 8583 (conjunto fixo e pequeno).</summary>
public static class CodigosResposta
{
    public const string Aprovada = "00";

    /// <summary>05 = não autorizada, 14 = cartão inválido, 51 = saldo insuficiente.</summary>
    public static readonly IReadOnlyList<string> Negacoes = ["05", "14", "51"];

    /// <summary>Aprovada exige "00"; Negada exige um código de <see cref="Negacoes"/>.</summary>
    public static bool Valido(ResultadoAutorizacao resultado, string? codigo) => resultado switch
    {
        ResultadoAutorizacao.Aprovada => codigo == Aprovada,
        ResultadoAutorizacao.Negada => codigo is not null && Negacoes.Contains(codigo),
        _ => false,
    };
}

/// <summary>Corpo do POST /autorizacoes/{id}/confirmacao, enviado pelo terminal (Worker).</summary>
public sealed record FinalizarAutorizacaoRequest(ResultadoAutorizacao Resultado, string Codigo);
