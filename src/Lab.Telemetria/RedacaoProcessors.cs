using System.Diagnostics;
using OpenTelemetry;
using OpenTelemetry.Logs;

namespace Lab.Telemetria;

/// <summary>
/// Camada 1 da redação nos spans: ao fim de cada span (antes do exporter, que é registrado depois),
/// mascara PAN em tags de texto e na descrição do status.
///
/// Eventos (ex.: "exception") não dá para corrigir aqui: no .NET 10 as tags de um ActivityEvent ficam numa
/// lista interna imutável. Por isso o Telemetria.RegistrarFalha já cria o evento mascarado; eventos de
/// instrumentações de terceiros ficam com a camada 2 (Collector).
/// </summary>
internal sealed class RedacaoSpanProcessor : BaseProcessor<Activity>
{
    public override void OnEnd(Activity span)
    {
        List<KeyValuePair<string, string>>? trocas = null;
        foreach (var (chave, valor) in span.TagObjects)
            if (valor is string texto && RedacaoPan.TentarMascarar(texto, out var mascarado))
                (trocas ??= []).Add(new(chave, mascarado));
        if (trocas is not null)
            foreach (var (chave, mascarado) in trocas)
                span.SetTag(chave, mascarado);

        if (RedacaoPan.TentarMascarar(span.StatusDescription, out var status))
            span.SetStatus(span.Status, status);
    }
}

/// <summary>
/// Camada 1 da redação nos logs: mascara PAN nos atributos (propriedades do message template), no texto
/// formatado e no corpo. A exceção vira os atributos exception.type/message/stacktrace já mascarados (com o
/// tipo original), porque a mensagem de uma Exception não pode ser alterada.
/// Não cobre os escopos (IncludeScopes): ficam com a camada 2 (Collector).
/// </summary>
internal sealed class RedacaoLogProcessor : BaseProcessor<LogRecord>
{
    public override void OnEnd(LogRecord log)
    {
        if (RedacaoPan.TentarMascarar(log.FormattedMessage, out var mensagem))
            log.FormattedMessage = mensagem;
        if (RedacaoPan.TentarMascarar(log.Body, out var corpo))
            log.Body = corpo;

        var atributos = log.Attributes;
        List<KeyValuePair<string, object?>>? novos = null;
        if (atributos is not null)
        {
            for (var i = 0; i < atributos.Count; i++)
            {
                if (atributos[i].Value is string texto && RedacaoPan.TentarMascarar(texto, out var mascarado))
                {
                    novos ??= [.. atributos];
                    novos[i] = new(atributos[i].Key, mascarado);
                }
            }
        }

        if (log.Exception is { } ex)
        {
            var mensagemEx = RedacaoPan.Mascarar(ex.Message);
            var pilha = RedacaoPan.Mascarar(ex.ToString());
            if (!ReferenceEquals(mensagemEx, ex.Message) || !ReferenceEquals(pilha, ex.ToString()))
            {
                // Mesmos nomes que o exporter OTLP usaria (semantic conventions de exceção).
                novos ??= atributos is null ? [] : [.. atributos];
                novos.Add(new("exception.type", ex.GetType().FullName));
                novos.Add(new("exception.message", mensagemEx));
                novos.Add(new("exception.stacktrace", pilha));
                log.Exception = null;
            }
        }

        if (novos is not null)
            log.Attributes = novos;
    }
}
