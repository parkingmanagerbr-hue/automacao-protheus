using IntegracaoProtheusParadigma.Api.Application;
using IntegracaoProtheusParadigma.Api.Domain;
using IntegracaoProtheusParadigma.Api.Infrastructure;
using IntegracaoProtheusParadigma.Api.Infrastructure.Paradigma;
using IntegracaoProtheusParadigma.Api.Infrastructure.Protheus;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));

builder.Services.AddSingleton<InMemoryStore>();
builder.Services.AddScoped<ProcessarNotaService>();
builder.Services.AddScoped<GerarOrdemService>();

// Modo mock (padrão) permite demonstrar o fluxo completo sem os ambientes reais.
var useMocks = builder.Configuration.GetValue("UseMocks", true);
if (useMocks)
{
    builder.Services.AddSingleton<IProtheusClient, ProtheusMockClient>();
    builder.Services.AddSingleton<IParadigmaClient, ParadigmaMockClient>();
}
else
{
    builder.Services.AddHttpClient<IProtheusClient, ProtheusApiClient>(c =>
        c.BaseAddress = new Uri(builder.Configuration["Protheus:BaseUrl"]
            ?? throw new InvalidOperationException("Protheus:BaseUrl não configurado")));
    builder.Services.AddHttpClient<IParadigmaClient, ParadigmaConnectClient>();
}

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

var api = app.MapGroup("/api");

// Upload da NF (XML da NF-e ou PDF do DANFE) → parse + enriquecimento Protheus
api.MapPost("/notas/upload", async (IFormFile arquivo, ProcessarNotaService service, CancellationToken ct) =>
{
    if (arquivo.Length == 0) return Results.BadRequest(new { erro = "Arquivo vazio." });
    try
    {
        await using var stream = arquivo.OpenReadStream();
        var nota = await service.ProcessarAsync(stream, arquivo.FileName, ct);
        return Results.Ok(nota);
    }
    catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or System.Xml.XmlException)
    {
        return Results.BadRequest(new { erro = ex.Message });
    }
}).DisableAntiforgery();

api.MapGet("/notas", (InMemoryStore store) =>
    store.Notas.Values.OrderByDescending(n => n.RecebidaEm));

api.MapGet("/notas/{id:guid}", (Guid id, InMemoryStore store) =>
    store.Notas.TryGetValue(id, out var nota) ? Results.Ok(nota) : Results.NotFound());

// Conferência: vincular manualmente um item da NF a um produto do Protheus
api.MapPost("/notas/{id:guid}/itens/{seq:int}/vincular", (Guid id, int seq, VincularItemRequest req, InMemoryStore store) =>
{
    if (!store.Notas.TryGetValue(id, out var nota)) return Results.NotFound();
    var item = nota.Itens.FirstOrDefault(i => i.Sequencia == seq);
    if (item is null) return Results.NotFound(new { erro = $"Item {seq} não encontrado." });
    item.CodigoProdutoProtheus = req.CodigoProduto;
    item.DescricaoProtheus = req.Descricao;
    return Results.Ok(nota);
});

// Geração da ordem de compra e envio ao Paradigma (EAI2 / Connect Tool)
api.MapPost("/notas/{id:guid}/gerar-ordem", async (Guid id, GerarOrdemService service, CancellationToken ct) =>
{
    try
    {
        var ordem = await service.GerarAsync(id, ct);
        return Results.Ok(ordem);
    }
    catch (KeyNotFoundException) { return Results.NotFound(); }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { erro = ex.Message }); }
});

api.MapGet("/ordens", (InMemoryStore store) =>
    store.Ordens.Values.OrderByDescending(o => o.CriadaEm));

api.MapGet("/ordens/{id:guid}/eai", (Guid id, InMemoryStore store) =>
    store.Ordens.TryGetValue(id, out var ordem) && ordem.MensagemEai is not null
        ? Results.Text(ordem.MensagemEai, "application/xml")
        : Results.NotFound());

// Dashboard simples (item 4 do plano do MVP)
api.MapGet("/dashboard", (InMemoryStore store) =>
{
    var notas = store.Notas.Values.ToList();
    var ordens = store.Ordens.Values.ToList();
    const int minutosPorRegularizacaoManual = 25; // estimativa para cálculo de ROI
    var enviadas = ordens.Count(o => o.Status is StatusOrdem.EnviadaParadigma or StatusOrdem.ConfirmadaParadigma);
    return new
    {
        notasRecebidas = notas.Count,
        notasSemOc = notas.Count(n => !n.PossuiOrdemCompra),
        emConferencia = notas.Count(n => n.Status == StatusNota.EmConferencia),
        ordensGeradas = enviadas,
        errosEnvio = ordens.Count(o => o.Status == StatusOrdem.ErroEnvio),
        valorTotalRegularizado = ordens.Where(o => o.Status != StatusOrdem.ErroEnvio).Sum(o => o.ValorTotal),
        minutosEconomizados = enviadas * minutosPorRegularizacaoManual,
        modoMock = useMocks
    };
});

app.Run();

public record VincularItemRequest(string CodigoProduto, string? Descricao);
