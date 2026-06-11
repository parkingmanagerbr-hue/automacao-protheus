using IntegracaoProtheusParadigma.Api.Domain;
using IntegracaoProtheusParadigma.Api.Infrastructure;
using IntegracaoProtheusParadigma.Api.Infrastructure.Paradigma;
using IntegracaoProtheusParadigma.Api.Infrastructure.Protheus;

namespace IntegracaoProtheusParadigma.Api.Application;

/// <summary>
/// Use cases da conferência do rascunho: completar pendências (fornecedor, produto,
/// condição de pagamento, centro de custo) e submeter — abrindo o pedido de compra
/// no Protheus via API. A propagação ao Paradigma segue a integração padrão EAI2.
/// </summary>
public class SubmeterOrdemService(IProtheusClient protheus, IParadigmaClient paradigma, InMemoryStore store, ILogger<SubmeterOrdemService> logger)
{
    public async Task<OrdemCompra> AtualizarAsync(Guid ordemId, AtualizarRascunhoRequest req, CancellationToken ct = default)
    {
        var ordem = ObterRascunho(ordemId);

        if (!string.IsNullOrWhiteSpace(req.CodigoFornecedor) && req.CodigoFornecedor != ordem.CodigoFornecedor)
        {
            var fornecedor = await protheus.BuscarFornecedorPorCodigoAsync(req.CodigoFornecedor.Trim(), ct)
                ?? throw new InvalidOperationException($"Fornecedor '{req.CodigoFornecedor}' não existe no cadastro do Protheus (SA2).");
            ordem.CodigoFornecedor = fornecedor.Codigo;
            ordem.LojaFornecedor = fornecedor.Loja;
            ordem.RazaoSocialFornecedor = fornecedor.RazaoSocial;
            ordem.CondicaoPagamento ??= fornecedor.CondicaoPagamento;
        }

        if (req.CondicaoPagamento is not null) ordem.CondicaoPagamento = NuloSeVazio(req.CondicaoPagamento);
        if (req.CentroCusto is not null) ordem.CentroCusto = NuloSeVazio(req.CentroCusto);
        if (req.Observacoes is not null) ordem.Observacoes = NuloSeVazio(req.Observacoes);
        if (req.Filial is not null && !string.IsNullOrWhiteSpace(req.Filial)) ordem.Filial = req.Filial.Trim();
        if (req.Armazem is not null && !string.IsNullOrWhiteSpace(req.Armazem)) ordem.Armazem = req.Armazem.Trim();
        if (req.DataEntrega is not null) ordem.DataEntrega = req.DataEntrega;

        return ordem;
    }

    public async Task<OrdemCompra> VincularItemAsync(Guid ordemId, int sequencia, string codigoProduto, CancellationToken ct = default)
    {
        var ordem = ObterRascunho(ordemId);
        var item = ordem.Itens.FirstOrDefault(i => i.Sequencia == sequencia)
            ?? throw new KeyNotFoundException($"Item {sequencia} não encontrado no rascunho.");

        // Validação no cadastro de produtos (SB1)
        var produto = await protheus.BuscarProdutoPorCodigoAsync(codigoProduto.Trim(), ct)
            ?? throw new InvalidOperationException($"Produto '{codigoProduto}' não existe no cadastro do Protheus (SB1).");

        item.CodigoProduto = produto.Codigo;
        item.DescricaoProtheus = produto.Descricao;
        return ordem;
    }

    public async Task<OrdemCompra> AdicionarItemAsync(Guid ordemId, AdicionarItemRequest req, CancellationToken ct = default)
    {
        var ordem = ObterRascunho(ordemId);

        var produto = await protheus.BuscarProdutoPorCodigoAsync(req.CodigoProduto.Trim(), ct)
            ?? throw new InvalidOperationException($"Produto '{req.CodigoProduto}' não existe no cadastro do Protheus (SB1).");

        if (req.Quantidade <= 0 || req.ValorUnitario <= 0)
            throw new InvalidOperationException("Quantidade e valor unitário devem ser maiores que zero.");

        ordem.Itens.Add(new ItemOrdemCompra
        {
            Sequencia = ordem.Itens.Count == 0 ? 1 : ordem.Itens.Max(i => i.Sequencia) + 1,
            CodigoProdutoFornecedor = req.CodigoProduto,
            Descricao = produto.Descricao,
            CodigoProduto = produto.Codigo,
            DescricaoProtheus = produto.Descricao,
            Unidade = produto.Unidade,
            Quantidade = req.Quantidade,
            ValorUnitario = req.ValorUnitario,
            ValorTotal = Math.Round(req.Quantidade * req.ValorUnitario, 2)
        });
        return ordem;
    }

    public OrdemCompra RemoverItem(Guid ordemId, int sequencia)
    {
        var ordem = ObterRascunho(ordemId);
        var removidos = ordem.Itens.RemoveAll(i => i.Sequencia == sequencia);
        if (removidos == 0)
            throw new KeyNotFoundException($"Item {sequencia} não encontrado no rascunho.");
        return ordem;
    }

    /// <summary>
    /// Confronta o arquivo de saída (payload MATA120) com a API do Protheus, campo a campo,
    /// ANTES de gravar: fornecedor (SA2), produtos (SB1), condição de pagamento (SE4),
    /// centro de custo (CTT) e consistência aritmética dos totais contra o valor da NF.
    /// </summary>
    public async Task<RelatorioValidacao> ValidarAsync(Guid ordemId, CancellationToken ct = default)
    {
        if (!store.Ordens.TryGetValue(ordemId, out var ordem))
            throw new KeyNotFoundException($"Ordem {ordemId} não encontrada.");
        store.Notas.TryGetValue(ordem.NotaFiscalId, out var nota);

        var rel = new RelatorioValidacao { OrdemId = ordem.Id };
        void Add(string campo, string? enviado, string? protheus, bool ok, string msg) =>
            rel.Campos.Add(new CampoValidado(campo, enviado, protheus, ok, msg));

        // C7_FORNECE / C7_LOJA — fornecedor existe? CNPJ do cadastro bate com o emitente da NF?
        if (string.IsNullOrEmpty(ordem.CodigoFornecedor))
        {
            Add("C7_FORNECE", null, null, false, "Fornecedor não informado no rascunho.");
        }
        else
        {
            var f = await protheus.BuscarFornecedorPorCodigoAsync(ordem.CodigoFornecedor, ct);
            if (f is null)
                Add("C7_FORNECE", ordem.CodigoFornecedor, null, false, "Código não encontrado no cadastro de fornecedores (SA2).");
            else
            {
                Add("C7_FORNECE", ordem.CodigoFornecedor, $"{f.Codigo} — {f.RazaoSocial}", true, "Fornecedor encontrado no SA2.");
                var cnpjNota = SoDigitos(ordem.CnpjFornecedor);
                if (!string.IsNullOrEmpty(cnpjNota))
                {
                    var bate = SoDigitos(f.Cnpj) == cnpjNota;
                    Add("CNPJ fornecedor × NF", cnpjNota, f.Cnpj, bate,
                        bate ? "CNPJ do cadastro confere com o emitente da NF."
                             : "CNPJ do cadastro DIFERE do emitente da NF — fornecedor errado?");
                }
            }
        }

        // C7_CONDPAG — existe na SE4?
        if (string.IsNullOrEmpty(ordem.CondicaoPagamento))
            Add("C7_CONDPAG", null, null, false, "Condição de pagamento não informada.");
        else
        {
            var ok = await protheus.CondicaoPagamentoExisteAsync(ordem.CondicaoPagamento, ct);
            Add("C7_CONDPAG", ordem.CondicaoPagamento, ok ? ordem.CondicaoPagamento : null, ok,
                ok ? "Condição de pagamento existe no SE4." : "Condição de pagamento não cadastrada no SE4.");
        }

        // C7_CC — existe na CTT?
        if (string.IsNullOrEmpty(ordem.CentroCusto))
            Add("C7_CC", null, null, false, "Centro de custo não informado.");
        else
        {
            var ok = await protheus.CentroCustoExisteAsync(ordem.CentroCusto, ct);
            Add("C7_CC", ordem.CentroCusto, ok ? ordem.CentroCusto : null, ok,
                ok ? "Centro de custo existe na CTT." : "Centro de custo não cadastrado na CTT.");
        }

        // Itens — C7_PRODUTO existe na SB1? UM confere? C7_TOTAL = quantidade × preço?
        if (ordem.Itens.Count == 0)
            Add("aItens", "0 itens", null, false, "Ordem sem itens.");
        foreach (var i in ordem.Itens)
        {
            var rotulo = $"C7_PRODUTO (item {i.Sequencia:D4})";
            if (string.IsNullOrEmpty(i.CodigoProduto))
            {
                Add(rotulo, i.CodigoProdutoFornecedor, null, false, "Item sem produto vinculado no SB1.");
                continue;
            }
            var p = await protheus.BuscarProdutoPorCodigoAsync(i.CodigoProduto, ct);
            if (p is null)
            {
                Add(rotulo, i.CodigoProduto, null, false, "Produto não encontrado no cadastro SB1.");
                continue;
            }
            Add(rotulo, i.CodigoProduto, $"{p.Codigo} — {p.Descricao}", true, "Produto encontrado no SB1.");

            var umOk = string.Equals(i.Unidade, p.Unidade, StringComparison.OrdinalIgnoreCase);
            Add($"C7_UM (item {i.Sequencia:D4})", i.Unidade, p.Unidade, umOk,
                umOk ? "Unidade de medida confere com o SB1." : "Unidade difere do SB1 — pode exigir 2ª UM/conversão.");

            var totalCalc = Math.Round(i.Quantidade * i.ValorUnitario, 2);
            var totOk = Math.Abs(totalCalc - i.ValorTotal) <= 0.01m;
            Add($"C7_TOTAL (item {i.Sequencia:D4})", i.ValorTotal.ToString("F2"), totalCalc.ToString("F2"), totOk,
                totOk ? "Total do item = quantidade × preço." : "Total do item não bate com quantidade × preço.");
        }

        // Soma dos itens × valor total da NF
        if (nota is not null && nota.ValorTotal > 0 && ordem.Itens.Count > 0)
        {
            var soma = ordem.Itens.Sum(i => i.ValorTotal);
            var ok = Math.Abs(soma - nota.ValorTotal) <= 0.01m;
            Add("Σ C7_TOTAL × valor da NF", soma.ToString("F2"), nota.ValorTotal.ToString("F2"), ok,
                ok ? "Soma dos itens confere com o valor total da NF."
                   : $"Soma dos itens ({soma:F2}) difere do valor da NF ({nota.ValorTotal:F2}).");
        }

        return rel;
    }

    public async Task<OrdemCompra> SubmeterAsync(Guid ordemId, CancellationToken ct = default)
    {
        var ordem = ObterRascunho(ordemId);

        var pendencias = ordem.Pendencias;
        if (pendencias.Count > 0)
            throw new InvalidOperationException("Rascunho com pendências: " + string.Join(" | ", pendencias));

        // Gate de qualidade: o arquivo só é gravado se a validação contra a API do Protheus passar.
        var validacao = await ValidarAsync(ordemId, ct);
        if (!validacao.Aprovado)
            throw new InvalidOperationException("Validação contra o Protheus reprovada: " +
                string.Join(" | ", validacao.Campos.Where(c => !c.Ok).Select(c => $"{c.Campo}: {c.Mensagem}")));

        try
        {
            // Gera o arquivo no formato da rotina automática MATA120 (o que será gravado no Protheus)
            ordem.PayloadProtheus = Mata120PayloadBuilder.Build(ordem);

            // Abre o pedido de compra (SC7) no Protheus — o "submete, abre a ordem" do processo.
            ordem.NumeroProtheus = await protheus.CriarPedidoCompraAsync(ordem, ct);
            ordem.Status = StatusOrdem.CriadaProtheus;
            ordem.SubmetidaEm = DateTime.UtcNow;

            if (store.Notas.TryGetValue(ordem.NotaFiscalId, out var nota))
            {
                nota.Status = StatusNota.OrdemGerada;
                nota.PossuiOrdemCompra = true;
                nota.NumeroOrdemExistente = ordem.NumeroProtheus;

                // Simula a propagação Protheus → Paradigma (integração padrão EAI2/Mensagem Única)
                ordem.MensagemEai = Eai2MessageBuilder.BuildOrdemCompra(ordem, nota);
                ordem.ProtocoloParadigma = await paradigma.EnviarOrdemAsync(ordem, ordem.MensagemEai, ct);
            }
        }
        catch (Exception ex)
        {
            ordem.Status = StatusOrdem.ErroEnvio;
            logger.LogError(ex, "Falha ao criar pedido no Protheus para o rascunho {Id}", ordem.Id);
            throw;
        }

        logger.LogInformation("Pedido {Numero} criado no Protheus a partir da NF {Nota} (protocolo Paradigma {Protocolo})",
            ordem.NumeroProtheus, ordem.NumeroNota, ordem.ProtocoloParadigma);
        return ordem;
    }

    private OrdemCompra ObterRascunho(Guid id)
    {
        if (!store.Ordens.TryGetValue(id, out var ordem))
            throw new KeyNotFoundException($"Ordem {id} não encontrada.");
        if (ordem.Status != StatusOrdem.Rascunho && ordem.Status != StatusOrdem.ErroEnvio)
            throw new InvalidOperationException($"A ordem já foi submetida (pedido {ordem.NumeroProtheus} no Protheus).");
        return ordem;
    }

    private static string? NuloSeVazio(string v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
    private static string SoDigitos(string? v) => new([.. (v ?? "").Where(char.IsDigit)]);
}

public record AtualizarRascunhoRequest(string? CodigoFornecedor, string? CondicaoPagamento, string? CentroCusto, string? Observacoes,
    string? Filial = null, string? Armazem = null, DateTime? DataEntrega = null);
public record AdicionarItemRequest(string CodigoProduto, decimal Quantidade, decimal ValorUnitario);
