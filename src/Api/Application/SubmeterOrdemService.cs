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
public class SubmeterOrdemService(IProtheusClient protheus, IParadigmaClient paradigma, ValidacaoProtheusService validacaoService, InMemoryStore store, ILogger<SubmeterOrdemService> logger)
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

        ordem.UltimaValidacao = await validacaoService.ValidarAsync(ordem.Id, ct);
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
        ordem.UltimaValidacao = await validacaoService.ValidarAsync(ordem.Id, ct);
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
        ordem.UltimaValidacao = await validacaoService.ValidarAsync(ordem.Id, ct);
        return ordem;
    }

    public async Task<OrdemCompra> RemoverItemAsync(Guid ordemId, int sequencia, CancellationToken ct = default)
    {
        var ordem = ObterRascunho(ordemId);
        var removidos = ordem.Itens.RemoveAll(i => i.Sequencia == sequencia);
        if (removidos == 0)
            throw new KeyNotFoundException($"Item {sequencia} não encontrado no rascunho.");
        ordem.UltimaValidacao = await validacaoService.ValidarAsync(ordem.Id, ct);
        return ordem;
    }

    /// <summary>Validação do arquivo de saída contra a API do Protheus (delegada ao serviço dedicado).</summary>
    public Task<RelatorioValidacao> ValidarAsync(Guid ordemId, CancellationToken ct = default) =>
        validacaoService.ValidarAsync(ordemId, ct);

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
}

public record AtualizarRascunhoRequest(string? CodigoFornecedor, string? CondicaoPagamento, string? CentroCusto, string? Observacoes,
    string? Filial = null, string? Armazem = null, DateTime? DataEntrega = null);
public record AdicionarItemRequest(string CodigoProduto, decimal Quantidade, decimal ValorUnitario);
