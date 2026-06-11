using IntegracaoProtheusParadigma.Api.Domain;
using IntegracaoProtheusParadigma.Api.Infrastructure;
using IntegracaoProtheusParadigma.Api.Infrastructure.Parsing;
using IntegracaoProtheusParadigma.Api.Infrastructure.Protheus;

namespace IntegracaoProtheusParadigma.Api.Application;

/// <summary>
/// Use case: receber a NF (XML ou PDF), validar contra os cadastros do Protheus
/// (fornecedor existe? produto existe?) e gerar automaticamente o rascunho de
/// ordem de compra com as pendências para o comprador completar.
/// </summary>
public class ProcessarNotaService(
    IProtheusClient protheus,
    ValidacaoProtheusService validacaoService,
    SubmeterOrdemService submeterService,
    IConfiguration config,
    InMemoryStore store,
    ILogger<ProcessarNotaService> logger)
{
    public async Task<(NotaFiscal Nota, OrdemCompra Rascunho)> ProcessarAsync(Stream arquivo, string nomeArquivo, CancellationToken ct = default)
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

        // Validação 1: fornecedor existe no cadastro (SA2)?
        // Em PDFs de NFS-e o texto traz prestador E tomador — todos os CNPJs candidatos são
        // confrontados com o SA2; o que estiver cadastrado como fornecedor é o escolhido.
        var candidatos = nota.CnpjCandidatos.Count > 0
            ? nota.CnpjCandidatos
            : (string.IsNullOrEmpty(nota.CnpjEmitente) ? [] : new List<string> { nota.CnpjEmitente });

        foreach (var cnpj in candidatos)
        {
            var f = await protheus.BuscarFornecedorPorCnpjAsync(cnpj, ct);
            if (f is not null)
            {
                nota.Fornecedor = f;
                nota.CnpjEmitente = cnpj;
                break;
            }
        }

        if (nota.Fornecedor is null)
        {
            if (candidatos.Count == 0)
                nota.Alertas.Add("CNPJ do emitente não identificado no arquivo.");
            else
                nota.Alertas.Add($"Nenhum dos CNPJs do documento ({string.Join(", ", candidatos)}) está no cadastro de fornecedores (SA2).");
        }

        // Validação 2: a NF já tem ordem de compra? (se tiver, não precisa regularizar)
        if (nota.Fornecedor is not null && !string.IsNullOrEmpty(nota.Numero))
        {
            nota.NumeroOrdemExistente = await protheus.BuscarPedidoExistenteAsync(nota.Fornecedor.Codigo, nota.Numero, ct);
            nota.PossuiOrdemCompra = nota.NumeroOrdemExistente is not null;
        }

        // Validação 3: produtos existem no cadastro (SB1/amarração SA5)?
        if (nota.Fornecedor is not null)
        {
            foreach (var item in nota.Itens)
            {
                var produto = await protheus.BuscarProdutoAsync(nota.Fornecedor.Codigo, item.CodigoProdutoFornecedor, item.Descricao, ct);
                if (produto is not null)
                {
                    item.CodigoProdutoProtheus = produto.Codigo;
                    item.DescricaoProtheus = produto.Descricao;
                }
            }
        }

        store.Notas[nota.Id] = nota;

        // Gera o rascunho da ordem de compra automaticamente (não bloqueia por pendência —
        // o que faltar o comprador completa na conferência antes de submeter).
        var rascunho = new OrdemCompra
        {
            NotaFiscalId = nota.Id,
            NumeroNota = nota.Numero,
            CnpjFornecedor = nota.CnpjEmitente,
            CodigoFornecedor = nota.Fornecedor?.Codigo,
            LojaFornecedor = nota.Fornecedor?.Loja ?? "01",
            RazaoSocialFornecedor = nota.Fornecedor?.RazaoSocial ?? nota.NomeEmitente,
            CondicaoPagamento = nota.Fornecedor?.CondicaoPagamento,
            ValorTotalNota = nota.ValorTotal,
            Itens = nota.Itens.Select(i => new ItemOrdemCompra
            {
                Sequencia = i.Sequencia,
                CodigoProdutoFornecedor = i.CodigoProdutoFornecedor,
                Descricao = i.Descricao,
                CodigoProduto = i.CodigoProdutoProtheus,
                DescricaoProtheus = i.DescricaoProtheus,
                Unidade = i.Unidade,
                Quantidade = i.Quantidade,
                ValorUnitario = i.ValorUnitario,
                ValorTotal = i.ValorTotal
            }).ToList()
        };

        store.Ordens[rascunho.Id] = rascunho;

        // Verificação automática dos requisitos mínimos contra a API do Protheus.
        // O resultado fica gravado no rascunho e sinaliza, na lista e na revisão,
        // quais campos impedem o envio.
        rascunho.UltimaValidacao = await validacaoService.ValidarAsync(rascunho.Id, ct);

        if (rascunho.ProntaParaEnvioAutomatico)
        {
            if (config.GetValue("Protheus:EnvioAutomatico", false))
            {
                // Pipeline de envio automático — só ativa com a conexão real configurada.
                try
                {
                    await submeterService.SubmeterAsync(rascunho.Id, ct);
                    logger.LogInformation("NF {Numero}: pedido {Pedido} criado automaticamente no Protheus", nota.Numero, rascunho.NumeroProtheus);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "NF {Numero}: falha no envio automático — mantida para revisão manual", nota.Numero);
                    nota.Alertas.Add($"Envio automático falhou ({ex.Message}) — revisar e submeter manualmente.");
                }
            }
            else
            {
                nota.Alertas.Add("Nota apta para envio automático ao Protheus — envio desabilitado (aguardando conexão).");
            }
        }
        else if (rascunho.UltimaValidacao.Falhas > 0)
        {
            nota.Alertas.Add($"Nota NÃO reúne os requisitos mínimos para envio: {rascunho.UltimaValidacao.Falhas} campo(s) sinalizado(s) para revisão.");
        }

        logger.LogInformation("NF {Numero} processada: {Itens} itens, rascunho com {Pendencias} pendência(s), validação {Validacao}",
            nota.Numero, nota.Itens.Count, rascunho.Pendencias.Count, rascunho.UltimaValidacao.Aprovado ? "APROVADA" : "REPROVADA");
        return (nota, rascunho);
    }
}
