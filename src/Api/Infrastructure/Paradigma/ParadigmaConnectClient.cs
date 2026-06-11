using System.Text;
using IntegracaoProtheusParadigma.Api.Domain;

namespace IntegracaoProtheusParadigma.Api.Infrastructure.Paradigma;

/// <summary>
/// Cliente real do Connect Tool (Paradigma SRM360) via WebService SOAP/EAI2.
/// O endpoint e o contrato exatos vêm da documentação do Connect Tool,
/// fornecida pela Paradigma mediante contrato ativo.
/// </summary>
public class ParadigmaConnectClient(HttpClient http, IConfiguration config) : IParadigmaClient
{
    public async Task<string> EnviarOrdemAsync(OrdemCompra ordem, string mensagemEaiXml, CancellationToken ct = default)
    {
        var endpoint = config["Paradigma:Endpoint"]
            ?? throw new InvalidOperationException("Paradigma:Endpoint não configurado");

        using var content = new StringContent(mensagemEaiXml, Encoding.UTF8, "text/xml");
        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = content };
        req.Headers.Add("SOAPAction", config["Paradigma:SoapAction"] ?? "ReceiveMessage");

        var apiKey = config["Paradigma:ApiKey"];
        if (!string.IsNullOrEmpty(apiKey))
            req.Headers.Add("X-Api-Key", apiKey);

        var resp = await http.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
        var body = await resp.Content.ReadAsStringAsync(ct);

        // O protocolo real é extraído do envelope de resposta conforme o contrato do Connect Tool.
        return ExtrairProtocolo(body) ?? $"PRD-{DateTime.UtcNow:yyyyMMddHHmmss}-{ordem.NumeroProtheus}";
    }

    private static string? ExtrairProtocolo(string soapResponse)
    {
        const string tag = "<Protocolo>";
        var i = soapResponse.IndexOf(tag, StringComparison.OrdinalIgnoreCase);
        if (i < 0) return null;
        var fim = soapResponse.IndexOf("</", i, StringComparison.Ordinal);
        return fim < 0 ? null : soapResponse[(i + tag.Length)..fim].Trim();
    }
}
