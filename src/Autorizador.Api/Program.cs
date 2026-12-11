using System.Text.Json.Serialization;
using Autorizador.Api.Autorizacoes;
using Autorizador.Api.Banco;
using Autorizador.Api.Diagnostico;
using Autorizador.Api.Infra;
using Autorizador.Api.Mensageria;
using Autorizador.Api.Saude;
using Lab.Telemetria;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

var builder = WebApplication.CreateBuilder(args);

var sqlConnectionString = builder.Configuration.GetConnectionString("Sql")
    ?? throw new InvalidOperationException("Configure ConnectionStrings__Sql (variável de ambiente).");
var chaos = ChaosOptions.Ler(builder.Configuration);

builder.AddTelemetria(
    tracing: t => t
        // /health/* fica fora: o healthcheck do Compose (a cada 10 s) geraria traces sem valor.
        .AddAspNetCoreInstrumentation(o => o.Filter = contexto => !contexto.Request.Path.StartsWithSegments("/health"))
        .AddSqlClientInstrumentation(),
    metricas: m => m.AddAspNetCoreInstrumentation());

builder.Services.AddProblemDetails();
builder.Services.ConfigureHttpJsonOptions(o =>
{
    // Rejeita campos que não existem no contrato (ex.: alguém tentando enviar "pan").
    o.SerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(chaos);
builder.Services.AddSingleton(new SqlConnectionFactory(sqlConnectionString));
builder.Services.AddSingleton<AutorizacaoRepository>();
builder.Services.AddSingleton<MetricasAutorizacao>();
builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection("RabbitMq"));
builder.Services.AddSingleton<PublicadorRabbitMq>();
builder.Services.AddSaude();

var app = builder.Build();

if (chaos.Ativo)
    app.Logger.LogWarning("Chaos ativo: CHAOS_SQL_DELAY_MS={AtrasoMs}, CHAOS_ERROR_RATE={TaxaErro}",
        chaos.AtrasoSql.TotalMilliseconds, chaos.TaxaErro);

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseChaosDeErros(chaos);

var parando = app.Lifetime.ApplicationStopping;
await Migrador.ExecutarAsync(sqlConnectionString, app.Logger, parando);
await app.Services.GetRequiredService<PublicadorRabbitMq>().InicializarAsync(parando);

app.MapSaude();
app.MapAutorizacoes();

// Só para o teste de redação (tools/teste-redacao): injeta o PAN público de teste na telemetria.
if (DebugPanEndpoints.Habilitado(app.Configuration))
{
    app.Logger.LogWarning("LAB_DEBUG_PAN ativo: POST /debug/pan injeta o PAN de teste na telemetria. Só para o teste de redação.");
    app.MapDebugPan();
}

app.Run();
