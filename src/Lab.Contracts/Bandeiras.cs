namespace Lab.Contracts;

/// <summary>Bandeiras fictícias aceitas pelo Lab. Lista fechada: fora dela, o POST recebe 400.</summary>
public static class Bandeiras
{
    public static readonly IReadOnlyList<string> Aceitas = ["Orbita", "Cometa", "Nebula", "Aurora"];

    /// <summary>Valor usado em métricas para qualquer bandeira fora da lista.</summary>
    public const string Outra = "outra";

    /// <summary>Ignora caixa e espaços; devolve o nome canônico (ex.: " orbita " → "Orbita").</summary>
    public static bool TryCanonica(string? bandeira, out string canonica)
    {
        canonica = Aceitas.FirstOrDefault(a => string.Equals(a, bandeira?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? "";
        return canonica.Length > 0;
    }

    /// <summary>
    /// Valor para atributo de métrica: nome em minúsculas, ou "outra". Defesa em profundidade:
    /// mesmo que algo fora da lista passe, a cardinalidade do atributo continua fechada (5 valores).
    /// </summary>
    public static string ParaMetrica(string? bandeira) =>
        TryCanonica(bandeira, out var canonica) ? canonica.ToLowerInvariant() : Outra;
}
