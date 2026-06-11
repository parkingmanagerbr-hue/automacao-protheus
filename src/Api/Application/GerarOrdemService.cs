using IntegracaoProtheusParadigma.Api.Domain;
using IntegracaoProtheusParadigma.Api.Infrastructure;
using IntegracaoProtheusParadigma.Api.Infrastructure.Paradigma;
using IntegracaoProtheusParadigma.Api.Infrastructure.Protheus;

namespace IntegracaoProtheusParadigma.Api.Application;

/// <summary>
/// Use case: a partir da NF conferida, gerar a ordem de compra e enviá-la
/// ao Paradigma SRM360 via mensagem EAI2 (Connect Tool).
/// </summary>
public class GerarOrdemService(IProtheusClient protheus, IParadigmaClient paradigma, InMemoryStore store, ILogger<GerarOrdemService> logger)
{
    public async Task<OrdemCompra> GerarAsync(Guid notaId, CancellationToken ct = default)
    {
        if (!store.Notas.TryGetValue(notaId, out var nota))
            throw new KeyNotFoundException($"Nota {notaId} não encontrada.");

        if (nota.Status == StatusNota.OrdemGerada)
            throw new InvalidOperationException($"A NF {nota.Numero} já possui ordem gerada (idempotência).");

        if (nota.Fornecedor is null)
            throw new InvalidOperationException("NF sem fornecedor vinculado no Protheus — cadastre/vincule o fornecedor antes de gerar a ordem.");

        if (nota.PossuiOrdemCompra)
            throw new InvalidOperationException($"A NF já possui ordem de compra no Protheus ({nota.NumeroOrdemExistente}) — não é necessário regularizar.");

        var itensSemVinculo = nota.Itens.Where(i => !i.ProdutoVinculado).ToList();
        if (nota.Itens.Count > 0 && itensSemVinculo.Count > 0)
            throw new InvalidOperationException($"Itens sem vínculo com produto Protheus: {string.Join(", ", itensSemVinculo.Select(i => i.Sequencia))}. Vincule-os na conferência.");

        var numero = await protheus.ObterProximoNumeroPedidoAsync(ct);

        var ordem = new OrdemCompra
        {
            NotaFiscalId = nota.Id,
            Numero = numero,
            CodigoFornecedor = nota.Fornecedor.Codigo,
            LojaFornecedor = nota.Fornecedor.Loja,
            RazaoSocialFornecedor = nota.Fornecedor.RazaoSocial,
            CondicaoPagamento = nota.Fornecedor.CondicaoPagamento,
            ValorTotal = nota.Itens.Count > 0 ? nota.Itens.Sum(i => i.ValorTotal) : nota.ValorTotal,
            Itens = nota.Itens.Select(i => new ItemOrdemCompra
            {
                Sequencia = i.Sequencia,
                CodigoProduto = i.CodigoProdutoProtheus!,
                Descricao = i.DescricaoProtheus ?? i.Descricao,
                Unidade = i.Unidade,
                Quantidade = i.Quantidade,
                ValorUnitario = i.ValorUnitario,
                ValorTotal = i.ValorTotal
            }).ToList()
        };

        ordem.MensagemEai = Eai2MessageBuilder.BuildOrdemCompra(ordem, nota);

        try
        {
            ordem.ProtocoloParadigma = await paradigma.EnviarOrdemAsync(ordem, ordem.MensagemEai, ct);
            ordem.Status = StatusOrdem.EnviadaParadigma;
            ordem.EnviadaEm = DateTime.UtcNow;
            nota.Status = StatusNota.OrdemGerada;
        }
        catch (Exception ex)
        {
            ordem.Status = StatusOrdem.ErroEnvio;
            logger.LogError(ex, "Falha ao enviar ordem {Numero} ao Paradigma", ordem.Numero);
            throw;
        }
        finally
        {
            store.Ordens[ordem.Id] = ordem;
        }

        logger.LogInformation("Ordem {Numero} gerada para NF {Nota} e enviada ao Paradigma (protocolo {Protocolo})",
            ordem.Numero, nota.Numero, ordem.ProtocoloParadigma);
        return ordem;
    }
}
