using System.Security.Claims;
using System.Threading.RateLimiting;
using IntegracaoProtheusParadigma.Api.Application;
using IntegracaoProtheusParadigma.Api.Domain;
using IntegracaoProtheusParadigma.Api.Infrastructure;
using IntegracaoProtheusParadigma.Api.Infrastructure.Monitor;
using IntegracaoProtheusParadigma.Api.Infrastructure.Paradigma;
using IntegracaoProtheusParadigma.Api.Infrastructure.Protheus;
using IntegracaoProtheusParadigma.Api.Infrastructure.Seguranca;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

const long TamanhoMaximoUpload = 10 * 1024 * 1024; // 10 MB

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));

builder.Services.AddSingleton<InMemoryStore>();
builder.Services.AddSingleton<UsuarioStore>();
builder.Services.AddSingleton<MonitorPastaConfigStore>();
builder.Services.AddScoped<ValidacaoProtheusService>();
builder.Services.AddScoped<ProcessarNotaService>();
builder.Services.AddScoped<SubmeterOrdemService>();

// Agente que vigia a pasta configurada e importa arquivos novos
builder.Services.AddSingleton<PastaMonitorService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<PastaMonitorService>());

// Autenticação por cookie: HttpOnly + SameSite=Strict (mitiga XSS/CSRF), expiração deslizante de 8h
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.Cookie.Name = "regnotas.auth";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Strict;
        o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest; // Always atrás de HTTPS em produção
        o.ExpireTimeSpan = TimeSpan.FromHours(8);
        o.SlidingExpiration = true;
        // API: devolve 401/403 em vez de redirecionar para página de login
        o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
        o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
    });
builder.Services.AddAuthorization(o =>
    o.AddPolicy("Admin", p => p.RequireRole("Admin")));

// Rate limit no login: 5 tentativas/minuto por IP (força bruta)
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("auth", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "anon",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(1) }));
});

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

// Headers de segurança
app.Use(async (ctx, next) =>
{
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["X-Frame-Options"] = "DENY";
    ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
    ctx.Response.Headers["Content-Security-Policy"] =
        "default-src 'self'; style-src 'self' 'unsafe-inline'; script-src 'self' 'unsafe-inline'; img-src 'self' data:";
    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

// ---------- Autenticação ----------
var auth = app.MapGroup("/api/auth");

auth.MapGet("/setup", (UsuarioStore usuarios) => new { precisaSetup = !usuarios.ExisteAlgumUsuario });

// Bootstrap: o PRIMEIRO usuário (Admin) pode ser criado sem login; depois disso,
// somente um Admin autenticado cadastra novos usuários.
auth.MapPost("/registrar", async (RegistrarRequest req, UsuarioStore usuarios, HttpContext http) =>
{
    var ehBootstrap = !usuarios.ExisteAlgumUsuario;
    if (!ehBootstrap && http.User.IsInRole("Admin") != true)
        return Results.StatusCode(http.User.Identity?.IsAuthenticated == true ? 403 : 401);

    try
    {
        var perfil = ehBootstrap ? "Admin" : (req.Perfil ?? "Comprador");
        var u = await usuarios.CriarAsync(req.Nome, req.Email, req.Login, req.Senha, perfil);
        return Results.Ok(new { u.Id, u.Nome, u.Login, u.Perfil });
    }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { erro = ex.Message }); }
}).RequireRateLimiting("auth");

auth.MapPost("/login", async (LoginRequest req, UsuarioStore usuarios, HttpContext http) =>
{
    var usuario = await usuarios.AutenticarAsync(req.Login ?? "", req.Senha ?? "");
    if (usuario is null)
        return Results.BadRequest(new { erro = "Usuário ou senha inválidos (ou conta temporariamente bloqueada)." });

    var claims = new List<Claim>
    {
        new(ClaimTypes.NameIdentifier, usuario.Id.ToString()),
        new(ClaimTypes.Name, usuario.Nome),
        new("login", usuario.Login),
        new(ClaimTypes.Role, usuario.Perfil)
    };
    await http.SignInAsync(new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)));
    return Results.Ok(new { usuario.Nome, usuario.Login, usuario.Perfil });
}).RequireRateLimiting("auth");

auth.MapPost("/logout", async (HttpContext http) => { await http.SignOutAsync(); return Results.Ok(); });

auth.MapGet("/me", (ClaimsPrincipal user) =>
    user.Identity?.IsAuthenticated == true
        ? Results.Ok(new { nome = user.Identity.Name, login = user.FindFirstValue("login"), perfil = user.FindFirstValue(ClaimTypes.Role) })
        : Results.Unauthorized());

auth.MapGet("/usuarios", (UsuarioStore usuarios) => usuarios.Listar()).RequireAuthorization("Admin");

// ---------- API de negócio (toda protegida por login) ----------
var api = app.MapGroup("/api").RequireAuthorization();

// Upload da NF (XML da NF-e ou PDF do DANFE/NFS-e) → validações Protheus + rascunho da ordem
api.MapPost("/notas/upload", async (IFormFile arquivo, ProcessarNotaService service, CancellationToken ct) =>
{
    if (arquivo.Length == 0) return Results.BadRequest(new { erro = "Arquivo vazio." });
    if (arquivo.Length > TamanhoMaximoUpload) return Results.BadRequest(new { erro = "Arquivo acima de 10 MB." });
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
api.MapDelete("/ordens/{id:guid}/itens/{seq:int}", (Guid id, int seq, SubmeterOrdemService service, CancellationToken ct) =>
    Executar(() => service.RemoverItemAsync(id, seq, ct)));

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

// ---------- Monitoramento da pasta ----------
api.MapGet("/monitor", (PastaMonitorService monitor) => monitor.Status);

api.MapPut("/monitor", (MonitorPastaConfig cfg, MonitorPastaConfigStore store) =>
{
    try { store.Atualizar(cfg); return Results.Ok(store.Config); }
    catch (InvalidOperationException ex) { return Results.BadRequest(new { erro = ex.Message }); }
}).RequireAuthorization("Admin");

// Dashboard simples (item 4 do plano do MVP)
api.MapGet("/dashboard", (InMemoryStore store, PastaMonitorService monitor) =>
{
    var notas = store.Notas.Values.ToList();
    var ordens = store.Ordens.Values.ToList();
    const int minutosPorRegularizacaoManual = 25; // estimativa para cálculo de ROI
    var criadas = ordens.Count(o => o.Status == StatusOrdem.CriadaProtheus);
    return new
    {
        notasRecebidas = notas.Count,
        rascunhosPendentes = ordens.Count(o => o.Status == StatusOrdem.Rascunho),
        comPendencias = ordens.Count(o => o.Status == StatusOrdem.Rascunho && !o.ProntaParaEnvioAutomatico),
        aptasEnvioAutomatico = ordens.Count(o => o.ProntaParaEnvioAutomatico),
        pedidosCriados = criadas,
        errosEnvio = ordens.Count(o => o.Status == StatusOrdem.ErroEnvio),
        valorTotalRegularizado = ordens.Where(o => o.Status == StatusOrdem.CriadaProtheus).Sum(o => o.ValorTotal),
        minutosEconomizados = criadas * minutosPorRegularizacaoManual,
        monitorAtivo = monitor.Status.Ativo,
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
public record RegistrarRequest(string Nome, string Email, string Login, string Senha, string? Perfil);
public record LoginRequest(string? Login, string? Senha);
