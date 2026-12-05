using System.Diagnostics.Metrics;
using Lab.Contracts;
using Lab.Telemetria;

namespace Autorizador.Api.Autorizacoes;

/// <summary>
/// Métricas de negócio da API (meter "PaymentsLab").
///
/// Regra de cardinalidade: só atributos com conjunto fixo e pequeno de valores.
/// - autorizacao.bandeira: orbita | cometa | nebula | aurora | outra (normalizada aqui dentro);
/// - autorizacao.resultado: aprovada | negada.
/// Nunca terminal.id, autorizacao.id, valor ou cartaoToken: esses ficam no trace.
/// </summary>
public sealed class MetricasAutorizacao
{
    private readonly Counter<long> _recebidas;
    private readonly Counter<long> _finalizadas;
    private readonly Histogram<double> _tempoAteConfirmacao;

    public MetricasAutorizacao(IMeterFactory fabrica)
    {
        var meter = fabrica.Create(Telemetria.NomeMeter);

        _recebidas = meter.CreateCounter<long>(
            "paymentslab.autorizacoes.recebidas", "{autorizacao}",
            "Autorizações novas aceitas pelo POST (replay idempotente e 400 não contam).");

        _finalizadas = meter.CreateCounter<long>(
            "paymentslab.autorizacoes.finalizadas", "{autorizacao}",
            "Autorizações que saíram de Pendente para Aprovada ou Negada (confirmação repetida não conta).");

        _tempoAteConfirmacao = meter.CreateHistogram<double>(
            "paymentslab.autorizacao.tempo_ate_confirmacao", "s",
            "Tempo entre a criação (POST) e a finalização pelo terminal.");
    }

    /// <summary>Só no INSERT novo.</summary>
    public void RegistrarRecebida(string bandeira) =>
        _recebidas.Add(1, new KeyValuePair<string, object?>("autorizacao.bandeira", Bandeiras.ParaMetrica(bandeira)));

    /// <summary>Só na transição efetiva Pendente → Aprovada|Negada.</summary>
    public void RegistrarFinalizada(string bandeira, ResultadoAutorizacao resultado, TimeSpan tempoAteConfirmacao)
    {
        var rotuloResultado = Rotulo(resultado);

        _finalizadas.Add(1,
            new KeyValuePair<string, object?>("autorizacao.bandeira", Bandeiras.ParaMetrica(bandeira)),
            new KeyValuePair<string, object?>("autorizacao.resultado", rotuloResultado));

        // Relógio pode andar para trás entre réplicas/containers: nunca registra negativo.
        _tempoAteConfirmacao.Record(Math.Max(0, tempoAteConfirmacao.TotalSeconds),
            new KeyValuePair<string, object?>("autorizacao.resultado", rotuloResultado));
    }

    private static string Rotulo(ResultadoAutorizacao resultado) => resultado switch
    {
        ResultadoAutorizacao.Aprovada => "aprovada",
        ResultadoAutorizacao.Negada => "negada",
        _ => throw new ArgumentOutOfRangeException(nameof(resultado), resultado, null),
    };
}
