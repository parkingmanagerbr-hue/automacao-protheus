using IntegracaoProtheusParadigma.Api.Domain;

namespace IntegracaoProtheusParadigma.Api.Infrastructure.Protheus;

/// <summary>
/// Mock do Protheus para demonstração do protótipo sem ambiente real.
/// Simula cadastros SA2 (fornecedores), SB1/SA5 (produtos/amarração) e criação de pedidos (SC7).
/// </summary>
public class ProtheusMockClient(ILogger<ProtheusMockClient> logger) : IProtheusClient
{
    private static int _sequencialPedido = 45120;

    private static readonly List<FornecedorProtheus> Fornecedores =
    [
        new() { Codigo = "000123", Loja = "01", Cnpj = "12345678000190", RazaoSocial = "ACO FORTE COMERCIO DE METAIS LTDA", CondicaoPagamento = "028", DescricaoCondicao = "28 DIAS", FornecedorRecorrente = true },
        new() { Codigo = "000487", Loja = "01", Cnpj = "98765432000155", RazaoSocial = "ELETRO INDUSTRIAL SUL LTDA", CondicaoPagamento = "030", DescricaoCondicao = "30 DIAS", FornecedorRecorrente = true },
        new() { Codigo = "000852", Loja = "01", Cnpj = "11222333000144", RazaoSocial = "SERVICOS TECNICOS PRIME EIRELI", CondicaoPagamento = "021", DescricaoCondicao = "21 DIAS", FornecedorRecorrente = false },
        new() { Codigo = "000777", Loja = "01", Cnpj = "53113791001790", RazaoSocial = "TOTVS S.A.", CondicaoPagamento = "030", DescricaoCondicao = "30 DIAS", FornecedorRecorrente = true },
    ];

    // Cadastro SE4 (condições de pagamento)
    private static readonly HashSet<string> CondicoesSe4 = new(StringComparer.OrdinalIgnoreCase)
        { "001", "021", "028", "030", "045" };

    // Cadastro CTT (centros de custo)
    private static readonly HashSet<string> CentrosCustoCtt = new(StringComparer.OrdinalIgnoreCase)
        { "CC-1010", "CC-2020", "CC-3030", "CC-ADM", "CC-TI" };

    // Cadastro SB1 (produtos) — chave: código Protheus
    private static readonly Dictionary<string, ProdutoProtheus> ProdutosSb1 = new(StringComparer.OrdinalIgnoreCase)
    {
        ["MP0001"] = new() { Codigo = "MP0001", Descricao = "CHAPA ACO CARBONO 3MM", Unidade = "KG", Ncm = "72085100" },
        ["MP0002"] = new() { Codigo = "MP0002", Descricao = "BARRA REDONDA 1/2 POL", Unidade = "KG", Ncm = "72142000" },
        ["EQ0010"] = new() { Codigo = "EQ0010", Descricao = "MOTOR ELETRICO TRIFASICO 5CV", Unidade = "UN", Ncm = "85015210" },
        ["EL0033"] = new() { Codigo = "EL0033", Descricao = "CABO FLEXIVEL 2,5MM2", Unidade = "MT", Ncm = "85444900" },
        ["SV0100"] = new() { Codigo = "SV0100", Descricao = "SERVICO MANUTENCAO INDUSTRIAL", Unidade = "UN", Ncm = null },
        ["SV0200"] = new() { Codigo = "SV0200", Descricao = "LICENCA DE USO DE SOFTWARE", Unidade = "UN", Ncm = null },
        ["SV0300"] = new() { Codigo = "SV0300", Descricao = "SUPORTE TECNICO EM INFORMATICA", Unidade = "UN", Ncm = null },
    };

    // Amarração SA5 — chave: código do produto no fornecedor
    private static readonly Dictionary<string, string> AmarracaoSa5 = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CHP-3MM"] = "MP0001",
        ["BRR-12"] = "MP0002",
        ["MTR-5CV"] = "EQ0010",
        ["CB-FLEX25"] = "EL0033",
    };

    public Task<FornecedorProtheus?> BuscarFornecedorPorCnpjAsync(string cnpj, CancellationToken ct = default)
    {
        var limpo = new string(cnpj.Where(char.IsDigit).ToArray());
        return Task.FromResult(Fornecedores.FirstOrDefault(f => f.Cnpj == limpo));
    }

    public Task<FornecedorProtheus?> BuscarFornecedorPorCodigoAsync(string codigo, CancellationToken ct = default) =>
        Task.FromResult(Fornecedores.FirstOrDefault(f => f.Codigo.Equals(codigo, StringComparison.OrdinalIgnoreCase)));

    public Task<ProdutoProtheus?> BuscarProdutoAsync(string codigoFornecedor, string codigoProdutoFornecedor, string descricao, CancellationToken ct = default)
    {
        if (AmarracaoSa5.TryGetValue(codigoProdutoFornecedor, out var codigoSb1))
            return Task.FromResult<ProdutoProtheus?>(ProdutosSb1[codigoSb1]);

        // fallback: tenta por descrição aproximada
        var porDescricao = ProdutosSb1.Values.FirstOrDefault(p =>
            descricao.Contains(p.Descricao.Split(' ')[0], StringComparison.OrdinalIgnoreCase));
        return Task.FromResult(porDescricao);
    }

    public Task<ProdutoProtheus?> BuscarProdutoPorCodigoAsync(string codigoProduto, CancellationToken ct = default) =>
        Task.FromResult(ProdutosSb1.TryGetValue(codigoProduto, out var p) ? p : null);

    public Task<bool> CondicaoPagamentoExisteAsync(string codigo, CancellationToken ct = default) =>
        Task.FromResult(CondicoesSe4.Contains(codigo));

    public Task<bool> CentroCustoExisteAsync(string codigo, CancellationToken ct = default) =>
        Task.FromResult(CentrosCustoCtt.Contains(codigo));

    public Task<string?> BuscarPedidoExistenteAsync(string codigoFornecedor, string numeroNota, CancellationToken ct = default)
    {
        // Cenário do projeto: NF chegou sem OC — mock sempre responde que não há pedido.
        return Task.FromResult<string?>(null);
    }

    public Task<string> CriarPedidoCompraAsync(OrdemCompra ordem, CancellationToken ct = default)
    {
        var numero = Interlocked.Increment(ref _sequencialPedido).ToString("D6");
        logger.LogInformation("MOCK Protheus: pedido de compra {Numero} criado (SC7) — fornecedor {Fornecedor}, {Itens} itens, total {Total:C}",
            numero, ordem.CodigoFornecedor, ordem.Itens.Count, ordem.ValorTotal);
        return Task.FromResult(numero);
    }
}
