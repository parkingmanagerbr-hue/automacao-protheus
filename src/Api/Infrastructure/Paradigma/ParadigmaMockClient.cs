using IntegracaoProtheusParadigma.Api.Domain;

namespace IntegracaoProtheusParadigma.Api.Infrastructure.Paradigma;

/// <summary>
/// Mock do Connect Tool do Paradigma SRM360 para demonstração.
/// Simula o aceite da mensagem EAI2 e devolve um protocolo.
/// </summary>
public class ParadigmaMockClient(ILogger<ParadigmaMockClient> logger) : IParadigmaClient
{
    public Task<string> EnviarOrdemAsync(OrdemCompra ordem, string mensagemEaiXml, CancellationToken ct = default)
    {
        var protocolo = $"PRD-{DateTime.UtcNow:yyyyMMddHHmmss}-{ordem.NumeroProtheus}";
        logger.LogInformation("MOCK Paradigma: ordem {Numero} recebida, protocolo {Protocolo}. Payload EAI2: {Bytes} bytes",
            ordem.NumeroProtheus, protocolo, mensagemEaiXml.Length);
        return Task.FromResult(protocolo);
    }
}
