using System.Diagnostics.Metrics;
using Lab.Telemetria;

namespace Terminal.Worker.Processamento;

/// <summary>
/// Métricas de negócio do Worker (meter "PaymentsLab").
///
/// A fila vai só como messaging.destination.template = "terminal.{id}" (um valor só): o nome real
/// da fila (terminal.17) carregaria o terminalId, e terminalId não entra em métrica.
/// lab.desfecho: ack | requeue | dlq | abortado.
/// </summary>
public sealed class MetricasWorker
{
    private const string TemplateFila = "terminal.{id}";

    private static readonly KeyValuePair<string, object?> AtributoTemplate =
        new("messaging.destination.template", TemplateFila);

    private readonly Counter<long> _mensagens;
    private readonly Histogram<double> _tempoNaFila;

    public MetricasWorker(IMeterFactory fabrica)
    {
        var meter = fabrica.Create(Telemetria.NomeMeter);

        _mensagens = meter.CreateCounter<long>(
            "paymentslab.worker.mensagens", "{mensagem}",
            "Entregas processadas pelo Worker, por desfecho (cada reentrega conta de novo).");

        _tempoNaFila = meter.CreateHistogram<double>(
            "paymentslab.mensagens.tempo_na_fila", "s",
            "Do publish (header lab-publicado-em) até a entrega ao Worker. Só cobre mensagens consumidas.");
    }

    /// <summary>Toda entrega com o header; numa reentrega inclui o tempo das tentativas anteriores.</summary>
    public void RegistrarTempoNaFila(long milissegundos) =>
        _tempoNaFila.Record(milissegundos / 1000.0, AtributoTemplate);

    /// <summary>Depois do ack/nack (ou do abort no shutdown).</summary>
    public void RegistrarMensagem(string desfecho) =>
        _mensagens.Add(1, new KeyValuePair<string, object?>("lab.desfecho", desfecho), AtributoTemplate);
}
