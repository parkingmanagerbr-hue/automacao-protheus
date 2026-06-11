using IntegracaoProtheusParadigma.Api.Domain;

namespace IntegracaoProtheusParadigma.Api.Infrastructure.Paradigma;

/// <summary>
/// Cliente do Paradigma SRM360 via Connect Tool (WebService/EAI2).
/// A especificação real depende da documentação do Connect Tool (contrato com a Paradigma).
/// </summary>
public interface IParadigmaClient
{
    /// <summary>Envia a ordem/pedido de compra ao portal. Retorna o protocolo de recebimento.</summary>
    Task<string> EnviarOrdemAsync(OrdemCompra ordem, string mensagemEaiXml, CancellationToken ct = default);
}
