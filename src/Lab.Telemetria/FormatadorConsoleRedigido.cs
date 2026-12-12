using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;

namespace Lab.Telemetria;

/// <summary>
/// Camada 1 da redação no console (stdout/stderr do container): o logger de console não passa pelo
/// OpenTelemetry nem pelo Collector, então é aqui que o PAN precisa ser mascarado.
/// Formato parecido com o "simple" padrão:
///   info: Categoria[EventId]
///         mensagem
///   (exceção, se houver)
/// </summary>
internal sealed class FormatadorConsoleRedigido() : ConsoleFormatter(Nome)
{
    public const string Nome = "redigido";

    private const string Recuo = "      ";

    public override void Write<TState>(in LogEntry<TState> entrada, IExternalScopeProvider? escopos, TextWriter saida)
    {
        var mensagem = entrada.Formatter(entrada.State, entrada.Exception);
        if (string.IsNullOrEmpty(mensagem) && entrada.Exception is null)
            return;

        saida.Write(Nivel(entrada.LogLevel));
        saida.Write(": ");
        saida.Write(entrada.Category);
        saida.Write('[');
        saida.Write(entrada.EventId.Id);
        saida.WriteLine(']');

        if (!string.IsNullOrEmpty(mensagem))
        {
            saida.Write(Recuo);
            saida.WriteLine(RedacaoPan.Mascarar(mensagem).ReplaceLineEndings(Environment.NewLine + Recuo));
        }

        if (entrada.Exception is not null)
            saida.WriteLine(RedacaoPan.Mascarar(entrada.Exception.ToString()));
    }

    private static string Nivel(LogLevel nivel) => nivel switch
    {
        LogLevel.Trace => "trce",
        LogLevel.Debug => "dbug",
        LogLevel.Information => "info",
        LogLevel.Warning => "warn",
        LogLevel.Error => "fail",
        LogLevel.Critical => "crit",
        _ => "none",
    };
}
