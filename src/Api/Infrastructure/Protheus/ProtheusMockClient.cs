using IntegracaoProtheusParadigma.Api.Domain;

namespace IntegracaoProtheusParadigma.Api.Infrastructure.Protheus;

/// <summary>
/// Mock do Protheus para demonstração do protótipo sem ambiente real.
/// Simula cadastros SA2 (fornecedores), SB1/SA5 (produtos/amarração) e numeração de pedidos.
/// </summary>
public class ProtheusMockClient : IProtheusClient
{
    private static int _sequencialPedido = 45120;

    private static readonly List<FornecedorProtheus> Fornecedores =
    [
        new() { Codigo = "000123", Loja = "01", Cnpj = "12345678000190", RazaoSocial = "ACO FORTE COMERCIO DE METAIS LTDA", CondicaoPagamento = "028", DescricaoCondicao = "28 DIAS", FornecedorRecorrente = true },
        new() { Codigo = "000487", Loja = "01", Cnpj = "98765432000155", RazaoSocial = "ELETRO INDUSTRIAL SUL LTDA", CondicaoPagamento = "030", DescricaoCondicao = "30 DIAS", FornecedorRecorrente = true },
        new() { Codigo = "000852", Loja = "01", Cnpj = "11222333000144", RazaoSocial = "SERVICOS TECNICOS PRIME EIRELI", CondicaoPagamento = "021", DescricaoCondicao = "21 DIAS", FornecedorRecorrente = false },
    ];

    private static readonly Dictionary<string, ProdutoProtheus> AmarracaoProdutos = new(StringComparer.OrdinalIgnoreCase)
    {
        // chave: codigoProdutoFornecedor
        ["CHP-3MM"] = new() { Codigo = "MP0001", Descricao = "CHAPA ACO CARBONO 3MM", Unidade = "KG", Ncm = "72085100" },
        ["BRR-12"] = new() { Codigo = "MP0002", Descricao = "BARRA REDONDA 1/2 POL", Unidade = "KG", Ncm = "72142000" },
        ["MTR-5CV"] = new() { Codigo = "EQ0010", Descricao = "MOTOR ELETRICO TRIFASICO 5CV", Unidade = "UN", Ncm = "85015210" },
        ["CB-FLEX25"] = new() { Codigo = "EL0033", Descricao = "CABO FLEXIVEL 2,5MM2", Unidade = "MT", Ncm = "85444900" },
    };

    public Task<FornecedorProtheus?> BuscarFornecedorPorCnpjAsync(string cnpj, CancellationToken ct = default)
    {
        var limpo = new string(cnpj.Where(char.IsDigit).ToArray());
        return Task.FromResult(Fornecedores.FirstOrDefault(f => f.Cnpj == limpo));
    }

    public Task<ProdutoProtheus?> BuscarProdutoAsync(string codigoFornecedor, string codigoProdutoFornecedor, string descricao, CancellationToken ct = default)
    {
        if (AmarracaoProdutos.TryGetValue(codigoProdutoFornecedor, out var produto))
            return Task.FromResult<ProdutoProtheus?>(produto);

        // fallback: tenta por descrição aproximada
        var porDescricao = AmarracaoProdutos.Values.FirstOrDefault(p =>
            descricao.Contains(p.Descricao.Split(' ')[0], StringComparison.OrdinalIgnoreCase));
        return Task.FromResult(porDescricao);
    }

    public Task<string?> BuscarPedidoExistenteAsync(string codigoFornecedor, string numeroNota, CancellationToken ct = default)
    {
        // Cenário do projeto: NF chegou sem OC — mock sempre responde que não há pedido.
        return Task.FromResult<string?>(null);
    }

    public Task<string> ObterProximoNumeroPedidoAsync(CancellationToken ct = default)
    {
        var n = Interlocked.Increment(ref _sequencialPedido);
        return Task.FromResult(n.ToString("D6"));
    }
}
