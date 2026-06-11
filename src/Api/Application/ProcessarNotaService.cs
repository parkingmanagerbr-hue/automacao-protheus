using IntegracaoProtheusParadigma.Api.Domain;
using IntegracaoProtheusParadigma.Api.Infrastructure;
using IntegracaoProtheusParadigma.Api.Infrastructure.Parsing;
using IntegracaoProtheusParadigma.Api.Infrastructure.Protheus;

namespace IntegracaoProtheusParadigma.Api.Application;

/// <summary>
/// Use case: receber a NF (XML ou PDF), enriquecer com os cadastros do Protheus
/// e preparar a tela de conferência.
/// </summary>
public class ProcessarNotaService(IProtheusClient protheus, InMemoryStore store, ILogger<ProcessarNotaService> logger)
{
    public async Task<NotaFiscal> ProcessarAsync(Stream arquivo, string nomeArquivo, CancellationToken ct = default)
    {
        var ext = Path.GetExtension(nomeArquivo).ToLowerInvariant();
        var nota = ext switch
        {
            ".xml" => NfeXmlParser.Parse(arquivo, nomeArquivo),
            ".pdf" => DanfePdfParser.Parse(arquivo, nomeArquivo),
            _ => throw new InvalidDataException($"Formato '{ext}' não suportado. Envie o XML da NF-e ou o PDF do DANFE.")
        };

        if (store.ChaveJaImportada(nota.ChaveAcesso))
            throw new InvalidOperationException($"A NF com chave {nota.ChaveAcesso} já foi importada (controle de idempotência).");

        nota.Status = StatusNota.EmConferencia;

        // Enriquecimento com cadastros Protheus
        if (!string.IsNullOrEmpty(nota.CnpjEmitente))
        {
            nota.Fornecedor = await protheus.BuscarFornecedorPorCnpjAsync(nota.CnpjEmitente, ct);
            if (nota.Fornecedor is null)
                nota.Alertas.Add($"Fornecedor CNPJ {nota.CnpjEmitente} não encontrado no Protheus (SA2). Cenário 'fornecedor novo': cadastrar antes de gerar a ordem.");
            else if (!nota.Fornecedor.FornecedorRecorrente)
                nota.Alertas.Add("Fornecedor não recorrente — verificar política de compras.");
        }
        else
        {
            nota.Alertas.Add("CNPJ do emitente não identificado no arquivo.");
        }

        // Verifica se a NF já possui ordem de compra (cenário 'NF com OC')
        if (nota.Fornecedor is not null && !string.IsNullOrEmpty(nota.Numero))
        {
            nota.NumeroOrdemExistente = await protheus.BuscarPedidoExistenteAsync(nota.Fornecedor.Codigo, nota.Numero, ct);
            nota.PossuiOrdemCompra = nota.NumeroOrdemExistente is not null;
            if (!nota.PossuiOrdemCompra)
                nota.Alertas.Add("NF sem ordem de compra no Protheus — regularização necessária (gerar ordem para o Paradigma).");
        }

        // Vincula itens da NF ao cadastro de produtos (SB1/SA5)
        if (nota.Fornecedor is not null)
        {
            foreach (var item in nota.Itens)
            {
                var produto = await protheus.BuscarProdutoAsync(nota.Fornecedor.Codigo, item.CodigoProdutoFornecedor, item.Descricao, ct);
                if (produto is not null)
                {
                    item.CodigoProdutoProtheus = produto.Codigo;
                    item.DescricaoProtheus = produto.Descricao;
                    if (!string.Equals(item.Unidade, produto.Unidade, StringComparison.OrdinalIgnoreCase))
                        nota.Alertas.Add($"Item {item.Sequencia}: unidade da NF ({item.Unidade}) difere do cadastro Protheus ({produto.Unidade}).");
                }
                else
                {
                    nota.Alertas.Add($"Item {item.Sequencia} ({item.CodigoProdutoFornecedor}) sem amarração no Protheus — vincular manualmente na conferência.");
                }
            }
        }

        store.Notas[nota.Id] = nota;
        logger.LogInformation("NF {Numero} processada: {Itens} itens, {Alertas} alertas", nota.Numero, nota.Itens.Count, nota.Alertas.Count);
        return nota;
    }
}
