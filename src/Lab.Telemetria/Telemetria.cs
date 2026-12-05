using System.Diagnostics;

namespace Lab.Telemetria;

/// <summary>Nomes e fontes de telemetria próprios do Lab, compartilhados entre API e Worker.</summary>
public static class Telemetria
{
    /// <summary>
    /// Nome do ActivitySource dos spans manuais (publish/process do RabbitMQ, autorizacao.criar/confirmar).
    /// O serviço que gerou o span é identificado pelo service.name (OTEL_SERVICE_NAME), não pela fonte.
    /// </summary>
    public const string NomeFonte = "PaymentsLab";

    public static readonly ActivitySource Fonte = new(NomeFonte);

    /// <summary>
    /// Nome do Meter das métricas de negócio. Os instrumentos são criados via IMeterFactory (DI) em
    /// MetricasAutorizacao (API) e MetricasWorker (Worker); aqui só fica o nome, para o AddMeter.
    /// </summary>
    public const string NomeMeter = "PaymentsLab";

    /// <summary>
    /// Buckets (em segundos) dos histogramas de duração do meter PaymentsLab: de 5 ms a 5 min.
    /// Os buckets padrão do SDK (0, 5, 10, 25 ... 10000) foram pensados para milissegundos; em segundos,
    /// quase tudo cairia no primeiro bucket e os percentis não diriam nada.
    /// </summary>
    public static readonly double[] BucketsSegundos =
        [0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 10, 30, 60, 120, 300];

    /// <summary>Registra a exceção no span (evento "exception") e marca o status como Error.</summary>
    public static void RegistrarFalha(this Activity? span, Exception ex)
    {
        if (span is null)
            return;
        span.AddException(ex);
        span.SetStatus(ActivityStatusCode.Error, ex.Message);
    }
}
