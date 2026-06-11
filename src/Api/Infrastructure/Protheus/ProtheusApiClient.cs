using System.Net.Http.Headers;
using System.Text.Json;
using IntegracaoProtheusParadigma.Api.Domain;

namespace IntegracaoProtheusParadigma.Api.Infrastructure.Protheus;

/// <summary>
/// Cliente real das REST APIs do Protheus.
/// Autentica via OAuth2 password grant e mantém o Bearer Token com renovação automática.
/// Requer servidor REST habilitado no appserver.ini (Protheus 12.1.17+).
/// </summary>
public class ProtheusApiClient(HttpClient http, IConfiguration config, ILogger<ProtheusApiClient> logger) : IProtheusClient
{
    private string? _token;
    private DateTime _tokenExpiraEm = DateTime.MinValue;
    private readonly SemaphoreSlim _tokenLock = new(1, 1);

    private async Task GarantirTokenAsync(CancellationToken ct)
    {
        if (_token is not null && DateTime.UtcNow < _tokenExpiraEm) return;
        await _tokenLock.WaitAsync(ct);
        try
        {
            if (_token is not null && DateTime.UtcNow < _tokenExpiraEm) return;

            var user = config["Protheus:Usuario"];
            var pass = config["Protheus:Senha"];
            using var req = new HttpRequestMessage(HttpMethod.Post, "api/oauth2/v1/token?grant_type=password");
            req.Headers.Add("username", user);
            req.Headers.Add("password", pass);

            var resp = await http.SendAsync(req, ct);
            resp.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            _token = doc.RootElement.GetProperty("access_token").GetString();
            var expiresIn = doc.RootElement.TryGetProperty("expires_in", out var e) ? e.GetInt32() : 3600;
            _tokenExpiraEm = DateTime.UtcNow.AddSeconds(expiresIn - 60);
            logger.LogInformation("Token OAuth2 Protheus renovado, expira em {ExpiresIn}s", expiresIn);
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    private async Task<JsonDocument?> GetAsync(string url, CancellationToken ct)
    {
        await GarantirTokenAsync(ct);
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        var resp = await http.SendAsync(req, ct);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        resp.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
    }

    public async Task<FornecedorProtheus?> BuscarFornecedorPorCnpjAsync(string cnpj, CancellationToken ct = default)
    {
        // Endpoint customizado ADVPL/TL++ exposto no SIGACOM (exemplo de contrato)
        using var doc = await GetAsync($"rest/fornecedores?cgc={cnpj}", ct);
        if (doc is null) return null;
        var f = doc.RootElement;
        return new FornecedorProtheus
        {
            Codigo = f.GetProperty("codigo").GetString() ?? "",
            Loja = f.GetProperty("loja").GetString() ?? "01",
            Cnpj = cnpj,
            RazaoSocial = f.GetProperty("razaoSocial").GetString() ?? "",
            CondicaoPagamento = f.TryGetProperty("condPgto", out var c) ? c.GetString() : null
        };
    }

    public async Task<ProdutoProtheus?> BuscarProdutoAsync(string codigoFornecedor, string codigoProdutoFornecedor, string descricao, CancellationToken ct = default)
    {
        using var doc = await GetAsync($"rest/produtos/amarracao?fornecedor={codigoFornecedor}&codFornecedor={Uri.EscapeDataString(codigoProdutoFornecedor)}", ct);
        if (doc is null) return null;
        var p = doc.RootElement;
        return new ProdutoProtheus
        {
            Codigo = p.GetProperty("codigo").GetString() ?? "",
            Descricao = p.GetProperty("descricao").GetString() ?? "",
            Unidade = p.TryGetProperty("um", out var u) ? u.GetString() ?? "UN" : "UN"
        };
    }

    public async Task<string?> BuscarPedidoExistenteAsync(string codigoFornecedor, string numeroNota, CancellationToken ct = default)
    {
        using var doc = await GetAsync($"rest/pedidos?fornecedor={codigoFornecedor}&nota={numeroNota}", ct);
        return doc?.RootElement.TryGetProperty("numero", out var n) == true ? n.GetString() : null;
    }

    public async Task<string> ObterProximoNumeroPedidoAsync(CancellationToken ct = default)
    {
        using var doc = await GetAsync("rest/pedidos/proximo-numero", ct);
        return doc?.RootElement.GetProperty("numero").GetString() ?? throw new InvalidOperationException("Protheus não retornou número de pedido");
    }
}
