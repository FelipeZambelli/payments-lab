using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace Lab.Telemetria;

public static class TelemetriaExtensions
{
    /// <summary>
    /// Liga traces, métricas e logs do OpenTelemetry. Toda a configuração de destino vem das variáveis
    /// padrão OTEL_* (OTEL_SERVICE_NAME, OTEL_EXPORTER_OTLP_ENDPOINT, OTEL_EXPORTER_OTLP_PROTOCOL,
    /// OTEL_RESOURCE_ATTRIBUTES), lidas pelo próprio SDK.
    ///
    /// O exporter OTLP só é registrado se OTEL_EXPORTER_OTLP_ENDPOINT estiver definido: sem a stack de
    /// observabilidade, o Lab sobe igual a antes, sem tentar exportar para lugar nenhum.
    /// </summary>
    /// <param name="tracing">Instrumentações específicas do serviço (ex.: ASP.NET Core e SqlClient na API).</param>
    /// <param name="metricas">Idem, para métricas.</param>
    public static IHostApplicationBuilder AddTelemetria(
        this IHostApplicationBuilder builder,
        Action<TracerProviderBuilder>? tracing = null,
        Action<MeterProviderBuilder>? metricas = null)
    {
        // Camada 1 da redação de PAN no console: o logger de console não passa pelo OpenTelemetry.
        builder.Logging.AddConsoleFormatter<FormatadorConsoleRedigido, ConsoleFormatterOptions>();
        builder.Services.Configure<ConsoleLoggerOptions>(o => o.FormatterName = FormatadorConsoleRedigido.Nome);

        var otel = builder.Services.AddOpenTelemetry()
            .WithTracing(t =>
            {
                // Camada 1 da redação de PAN nos spans. Registrado antes do exporter (UseOtlpExporter, abaixo):
                // os processors rodam na ordem de registro, então o span já sai mascarado.
                t.AddProcessor(new RedacaoSpanProcessor())
                 .AddSource(Telemetria.NomeFonte)
                 .AddHttpClientInstrumentation();
                tracing?.Invoke(t);
            })
            .WithMetrics(m =>
            {
                // System.Runtime: meter nativo do .NET 9+ (GC, heap, threads, exceções).
                m.AddMeter("System.Runtime", Telemetria.NomeMeter)
                 .AddHttpClientInstrumentation()
                 // Uma View para todo histograma do PaymentsLab com unidade "s": buckets em segundos.
                 .AddView(instrumento =>
                     instrumento.Meter.Name == Telemetria.NomeMeter && instrumento.Unit == "s"
                         ? new ExplicitBucketHistogramConfiguration { Boundaries = Telemetria.BucketsSegundos }
                         : null);
                metricas?.Invoke(m);
            })
            // Camada 1 da redação de PAN nos logs (mesma regra de ordem dos spans).
            .WithLogging(configureBuilder: l => l.AddProcessor(new RedacaoLogProcessor()), configureOptions: o =>
            {
                // Mantém o texto final e as propriedades do message template (AutorizacaoId, TerminalId...).
                o.IncludeFormattedMessage = true;
                o.IncludeScopes = true;
            });

        if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
            otel.UseOtlpExporter();

        return builder;
    }
}
