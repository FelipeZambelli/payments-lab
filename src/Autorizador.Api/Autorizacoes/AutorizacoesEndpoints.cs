using Autorizador.Api.Mensageria;
using Lab.Contracts;
using Lab.Telemetria;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Autorizador.Api.Autorizacoes;

public static class AutorizacoesEndpoints
{
    public static IEndpointRouteBuilder MapAutorizacoes(this IEndpointRouteBuilder app)
    {
        var grupo = app.MapGroup("/autorizacoes");
        grupo.MapPost("/", Criar);
        grupo.MapGet("/{id:guid}", Obter).WithName(nameof(Obter));
        grupo.MapPost("/{id:guid}/confirmacao", Confirmar);
        return app;
    }

    /// <summary>
    /// Grava como Pendente e publica AutorizacaoCriada em "terminais" com routing key "terminal.{id}".
    /// Mesma idempotencyKey → mesmo autorizacaoId. Só republica se a publicação anterior não chegou
    /// a ser confirmada pelo broker (PublicadaEm nulo).
    /// Span "autorizacao.criar": só ids, terminal e bandeira; nunca valor nem cartaoToken.
    /// </summary>
    private static async Task<Results<Accepted<CriarAutorizacaoResponse>, ValidationProblem>> Criar(
        CriarAutorizacaoRequest request,
        AutorizacaoRepository repositorio,
        PublicadorRabbitMq publicador,
        MetricasAutorizacao metricas,
        TimeProvider relogio,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        var logger = loggerFactory.CreateLogger("Autorizacoes");
        var erros = request.Validar();
        if (erros.Count > 0)
            return TypedResults.ValidationProblem(erros);

        using var span = Telemetria.Fonte.StartActivity("autorizacao.criar");
        span?.SetTag("terminal.id", request.TerminalId);
        Bandeiras.TryCanonica(request.Bandeira, out var bandeira); // já validada: sempre true aqui
        span?.SetTag("autorizacao.bandeira", bandeira);

        var autorizacao = await repositorio.ObterPorIdempotencyKeyAsync(request.IdempotencyKey!, ct);
        var idempotente = autorizacao is not null;
        if (autorizacao is null)
        {
            var nova = new Autorizacao
            {
                Id = Guid.CreateVersion7(),
                IdempotencyKey = request.IdempotencyKey!,
                TerminalId = request.TerminalId,
                Valor = request.Valor,
                Bandeira = bandeira,
                CartaoToken = request.CartaoToken,
                Status = StatusAutorizacao.Pendente,
                CriadaEm = relogio.GetUtcNow(),
            };

            // Se outra requisição com a mesma chave inseriu entre o SELECT e o INSERT, usa a dela.
            if (await repositorio.InserirAsync(nova, ct))
            {
                autorizacao = nova;
                metricas.RegistrarRecebida(nova.Bandeira);
            }
            else
            {
                idempotente = true;
                autorizacao = await repositorio.ObterPorIdempotencyKeyAsync(nova.IdempotencyKey, ct)
                    ?? throw new InvalidOperationException("IdempotencyKey duplicada, mas registro não encontrado.");
            }
        }

        span?.SetTag("autorizacao.id", autorizacao.Id.ToString());
        span?.SetTag("autorizacao.idempotente", idempotente);

        if (autorizacao.PublicadaEm is null)
        {
            var mensagem = new AutorizacaoCriada(
                autorizacao.Id, autorizacao.TerminalId, autorizacao.Valor,
                autorizacao.Bandeira, autorizacao.CartaoToken, autorizacao.CriadaEm);

            await publicador.PublicarAsync(mensagem, Topologia.RoutingKeyTerminal(autorizacao.TerminalId), autorizacao.Id, ct);
            await repositorio.MarcarPublicadaAsync(autorizacao.Id, relogio.GetUtcNow(), ct);
            logger.LogInformation("Autorização {AutorizacaoId} publicada para terminal {TerminalId}",
                autorizacao.Id, autorizacao.TerminalId);
        }

        return TypedResults.Accepted($"/autorizacoes/{autorizacao.Id}", new CriarAutorizacaoResponse(autorizacao.Id));
    }

    private static async Task<Results<Ok<AutorizacaoResponse>, NotFound>> Obter(
        Guid id, AutorizacaoRepository repositorio, CancellationToken ct)
    {
        var autorizacao = await repositorio.ObterAsync(id, ct);
        return autorizacao is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(AutorizacaoResponse.De(autorizacao));
    }

    /// <summary>
    /// O terminal devolve a resposta do emissor: Pendente → Aprovada|Negada, e publica AutorizacaoConfirmada
    /// com routing key "confirmacao.{terminalId}".
    /// Idempotente: repetir com o mesmo resultado retorna 200 com o estado atual, sem efeito e sem republicar;
    /// com resultado diferente do já gravado, 409 + warning (o primeiro resultado vale).
    /// AutorizacaoConfirmada não tem consumidor por enquanto: o broker descarta em silêncio, por design.
    /// No trace, esse publish sem process é indistinguível de mensagem perdida (detecção: Semana 6).
    /// </summary>
    private static async Task<Results<Ok<AutorizacaoResponse>, NotFound, ValidationProblem, ProblemHttpResult>> Confirmar(
        Guid id,
        FinalizarAutorizacaoRequest? request,
        AutorizacaoRepository repositorio,
        PublicadorRabbitMq publicador,
        MetricasAutorizacao metricas,
        TimeProvider relogio,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        var erros = request.Validar();
        if (erros.Count > 0)
            return TypedResults.ValidationProblem(erros);

        var (resultado, codigo) = (request!.Resultado, request.Codigo);

        using var span = Telemetria.Fonte.StartActivity("autorizacao.confirmar");
        span?.SetTag("autorizacao.id", id.ToString());
        span?.SetTag("autorizacao.resultado", resultado.ToString());
        span?.SetTag("autorizacao.codigo_resposta", codigo);

        var finalizada = await repositorio.FinalizarAsync(id, resultado, codigo, relogio.GetUtcNow(), ct);
        if (finalizada is null)
        {
            var atual = await repositorio.ObterAsync(id, ct);
            if (atual is null)
            {
                span?.SetTag("autorizacao.encontrada", false);
                return TypedResults.NotFound();
            }

            span?.SetTag("terminal.id", atual.TerminalId);
            span?.SetTag("autorizacao.ja_finalizada", true);

            if (atual.Status.ToString() == resultado.ToString())
                return TypedResults.Ok(AutorizacaoResponse.De(atual));

            // Resultado diferente do já gravado: o primeiro vale; o terminal mandou algo inconsistente.
            var detalhe = $"Autorização já finalizada como {atual.Status}; recebido {resultado}.";
            span?.SetStatus(System.Diagnostics.ActivityStatusCode.Error, detalhe);
            loggerFactory.CreateLogger("Autorizacoes").LogWarning(
                "Conflito ao finalizar {AutorizacaoId}: já está {StatusAtual}, terminal enviou {ResultadoRecebido}",
                id, atual.Status, resultado);
            return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "Resultado conflitante", detail: detalhe);
        }

        span?.SetTag("terminal.id", finalizada.TerminalId);
        span?.SetTag("autorizacao.ja_finalizada", false);
        metricas.RegistrarFinalizada(finalizada.Bandeira, resultado, finalizada.FinalizadaEm!.Value - finalizada.CriadaEm);

        var mensagem = new AutorizacaoConfirmada(
            finalizada.Id, finalizada.TerminalId, resultado, codigo, finalizada.FinalizadaEm!.Value);
        await publicador.PublicarAsync(mensagem, Topologia.RoutingKeyConfirmacao(finalizada.TerminalId), finalizada.Id, ct);

        return TypedResults.Ok(AutorizacaoResponse.De(finalizada));
    }
}
