using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace Lab.Telemetria;

/// <summary>
/// Camada 1 da redação de PAN (a camada 2 é o Collector): encontra sequências de 13 a 19 dígitos (com espaço
/// ou hífen opcionais entre eles), confere o dígito verificador Luhn e mascara as que passam como 6 + 4
/// (ex.: 16 dígitos → "411111******1111"). Sequências que não passam no Luhn (ids, NSU, timestamps) ficam
/// intactas: mascarar qualquer sequência de dígitos destruiria telemetria útil.
///
/// Função pura, sem estado: usada pelos processors de span e de log e pelo formatter de console.
/// </summary>
public static partial class RedacaoPan
{
    private const int MinDigitos = 13;
    private const int MaxDigitos = 19;

    // Dígito, seguido de 12 a 18 grupos "separador opcional + dígito", sem dígito colado antes ou depois.
    [GeneratedRegex(@"(?<!\d)\d(?:[ -]?\d){12,18}(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex Candidato();

    /// <summary>Devolve o texto com todo PAN válido (Luhn) mascarado; sem PAN, devolve a mesma instância.</summary>
    [return: NotNullIfNotNull(nameof(texto))]
    public static string? Mascarar(string? texto) =>
        TentarMascarar(texto, out var mascarado) ? mascarado : texto;

    /// <summary>true se havia PAN válido; <paramref name="mascarado"/> recebe o texto já mascarado.</summary>
    public static bool TentarMascarar(string? texto, [NotNullWhen(true)] out string? mascarado)
    {
        mascarado = null;
        if (texto is null || !TemDigitosSuficientes(texto))
            return false;

        var alterou = false;
        var resultado = Candidato().Replace(texto, m =>
        {
            var digitos = SoDigitos(m.ValueSpan);
            if (digitos.Length is < MinDigitos or > MaxDigitos || !Luhn(digitos))
                return m.Value;
            alterou = true;
            return string.Concat(digitos.AsSpan(0, 6), new string('*', digitos.Length - 10), digitos.AsSpan(digitos.Length - 4));
        });

        if (!alterou)
            return false;
        mascarado = resultado;
        return true;
    }

    // Atalho barato para o caso comum (texto sem 13 dígitos não pode ter PAN): evita rodar a regex.
    private static bool TemDigitosSuficientes(string texto)
    {
        var total = 0;
        foreach (var c in texto)
            if (char.IsAsciiDigit(c) && ++total >= MinDigitos)
                return true;
        return false;
    }

    private static string SoDigitos(ReadOnlySpan<char> trecho)
    {
        Span<char> buffer = stackalloc char[trecho.Length];
        var n = 0;
        foreach (var c in trecho)
            if (char.IsAsciiDigit(c))
                buffer[n++] = c;
        return new string(buffer[..n]);
    }

    // Luhn: da direita para a esquerda, dobra um dígito sim, outro não (subtrai 9 se passar de 9); soma % 10 == 0.
    private static bool Luhn(string digitos)
    {
        var soma = 0;
        var dobrar = false;
        for (var i = digitos.Length - 1; i >= 0; i--)
        {
            var d = digitos[i] - '0';
            if (dobrar && (d *= 2) > 9)
                d -= 9;
            soma += d;
            dobrar = !dobrar;
        }
        return soma % 10 == 0;
    }
}
