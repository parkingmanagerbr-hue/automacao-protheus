using IntegracaoProtheusParadigma.Api.Domain;

namespace IntegracaoProtheusParadigma.Api.Infrastructure.Protheus;

/// <summary>
/// Cliente para as REST APIs do Protheus (SIGACOM).
/// Implementação real usa OAuth2/JWT (POST /api/oauth2/v1/token?grant_type=password).
/// </summary>
public interface IProtheusClient
{
    Task<FornecedorProtheus?> BuscarFornecedorPorCnpjAsync(string cnpj, CancellationToken ct = default);

    Task<FornecedorProtheus?> BuscarFornecedorPorCodigoAsync(string codigo, CancellationToken ct = default);

    /// <summary>Busca produto no cadastro SB1 pelo código do produto no fornecedor (amarração SA5) ou descrição.</summary>
    Task<ProdutoProtheus?> BuscarProdutoAsync(string codigoFornecedor, string codigoProdutoFornecedor, string descricao, CancellationToken ct = default);

    /// <summary>Valida se o produto existe no cadastro SB1 pelo código Protheus.</summary>
    Task<ProdutoProtheus?> BuscarProdutoPorCodigoAsync(string codigoProduto, CancellationToken ct = default);

    /// <summary>Valida se a condição de pagamento existe no cadastro SE4.</summary>
    Task<bool> CondicaoPagamentoExisteAsync(string codigo, CancellationToken ct = default);

    /// <summary>Valida se o centro de custo existe no cadastro CTT.</summary>
    Task<bool> CentroCustoExisteAsync(string codigo, CancellationToken ct = default);

    /// <summary>Verifica se já existe pedido de compra (SC7) em aberto para o fornecedor cobrindo a NF.</summary>
    Task<string?> BuscarPedidoExistenteAsync(string codigoFornecedor, string numeroNota, CancellationToken ct = default);

    /// <summary>Cria o pedido de compra (SC7) no Protheus a partir do rascunho submetido. Retorna o número do pedido.</summary>
    Task<string> CriarPedidoCompraAsync(OrdemCompra ordem, CancellationToken ct = default);
}

public class ProdutoProtheus
{
    public string Codigo { get; set; } = "";
    public string Descricao { get; set; } = "";
    public string Unidade { get; set; } = "UN";
    public string? Ncm { get; set; }
}
