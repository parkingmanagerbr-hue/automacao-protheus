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
builder.Services.AddScoped<SubmeterOrdemService>();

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

// Upload da NF (XML da NF-e ou PDF do DANFE) → validações Protheus + rascunho da ordem
api.MapPost("/notas/upload", async (IFormFile arquivo, ProcessarNotaService service, CancellationToken ct) =>
{
    if (arquivo.Length == 0) return Results.BadRequest(new { erro = "Arquivo vazio." });
    try
    {
        await using var stream = arquivo.OpenReadStream();
        var (nota, rascunho) = await service.ProcessarAsync(stream, arquivo.FileName, ct);
        return Results.Ok(new { nota, rascunho });
    }
    catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or System.Xml.XmlException)
    {
        return Results.BadRequest(new { erro = ex.Message });
    }
}).DisableAntiforgery();

api.MapGet("/notas", (InMemoryStore store) =>
    store.Notas.Values.OrderByDescending(n => n.RecebidaEm));

// Rascunhos de ordem de compra (conferência)
api.MapGet("/ordens", (InMemoryStore store) =>
    store.Ordens.Values.OrderByDescending(o => o.CriadaEm));

// Completar pendências do rascunho (fornecedor, cond. pgto, centro de custo, observações)
api.MapPut("/ordens/{id:guid}", (Guid id, AtualizarRascunhoRequest req, SubmeterOrdemService service, CancellationToken ct) =>
    Executar(() => service.AtualizarAsync(id, req, ct)));

// Vincular item ao produto do cadastro Protheus (valida existência no SB1)
api.MapPost("/ordens/{id:guid}/itens/{seq:int}/vincular", (Guid id, int seq, VincularItemRequest req, SubmeterOrdemService service, CancellationToken ct) =>
    Executar(() => service.VincularItemAsync(id, seq, req.CodigoProduto, ct)));

// Incluir item manualmente (caso PDF, onde itens não são extraídos)
api.MapPost("/ordens/{id:guid}/itens", (Guid id, AdicionarItemRequest req, SubmeterOrdemService service, CancellationToken ct) =>
    Executar(() => service.AdicionarItemAsync(id, req, ct)));

// Remover item do rascunho
api.MapDelete("/ordens/{id:guid}/itens/{seq:int}", (Guid id, int seq, SubmeterOrdemService service) =>
    Executar(() => Task.FromResult(service.RemoverItem(id, seq))));

// Submeter: abre o pedido de compra (SC7) no Protheus
api.MapPost("/ordens/{id:guid}/submeter", (Guid id, SubmeterOrdemService service, CancellationToken ct) =>
    Executar(() => service.SubmeterAsync(id, ct)));

// Validação do arquivo de saída contra a API do Protheus (campo a campo, antes de gravar)
api.MapGet("/ordens/{id:guid}/validacao", async (Guid id, SubmeterOrdemService service, CancellationToken ct) =>
{
    try { return Results.Ok(await service.ValidarAsync(id, ct)); }
    catch (KeyNotFoundException ex) { return Results.NotFound(new { erro = ex.Message }); }
});

// Arquivo gerado para o Protheus (payload MATA120/ExecAuto) — download
api.MapGet("/ordens/{id:guid}/protheus", (Guid id, InMemoryStore store) =>
{
    if (!store.Ordens.TryGetValue(id, out var ordem)) return Results.NotFound();
    var payload = ordem.PayloadProtheus ?? Mata120PayloadBuilder.Build(ordem);
    return Results.File(System.Text.Encoding.UTF8.GetBytes(payload), "application/json",
        $"MATA120_NF{ordem.NumeroNota ?? "sem-numero"}_{(ordem.NumeroProtheus ?? "rascunho")}.json");
});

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
    var criadas = ordens.Count(o => o.Status == StatusOrdem.CriadaProtheus);
    return new
    {
        notasRecebidas = notas.Count,
        rascunhosPendentes = ordens.Count(o => o.Status == StatusOrdem.Rascunho),
        comPendencias = ordens.Count(o => o.Status == StatusOrdem.Rascunho && o.Pendencias.Count > 0),
        pedidosCriados = criadas,
        errosEnvio = ordens.Count(o => o.Status == StatusOrdem.ErroEnvio),
        valorTotalRegularizado = ordens.Where(o => o.Status == StatusOrdem.CriadaProtheus).Sum(o => o.ValorTotal),
        minutosEconomizados = criadas * minutosPorRegularizacaoManual,
        modoMock = useMocks
    };
});

// Diagnóstico (apenas dev): texto bruto que o extrator enxerga no PDF
if (app.Environment.IsDevelopment())
{
    api.MapPost("/debug/pdf-texto", (IFormFile arquivo) =>
    {
        using var ms = new MemoryStream();
        arquivo.OpenReadStream().CopyTo(ms);
        using var doc = UglyToad.PdfPig.PdfDocument.Open(ms.ToArray());
        var texto = string.Join("\n", doc.GetPages()
            .Select(p => UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor.ContentOrderTextExtractor.GetText(p)));
        return Results.Text(texto);
    }).DisableAntiforgery();
}

app.Run();

static async Task<IResult> Executar(Func<Task<OrdemCompra>> acao)
{
    try { return Results.Ok(await acao()); }
    catch (KeyNotFoundException ex) { return Results.NotFound(new { erro = ex.Message }); }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { erro = ex.Message }); }
}

public record VincularItemRequest(string CodigoProduto);
