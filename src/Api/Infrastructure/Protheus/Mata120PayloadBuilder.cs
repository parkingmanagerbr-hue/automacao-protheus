using System.Text.Json;
using IntegracaoProtheusParadigma.Api.Domain;

namespace IntegracaoProtheusParadigma.Api.Infrastructure.Protheus;

/// <summary>
/// Monta o payload de inclusão de pedido de compra no formato da rotina automática
/// MATA120 (MSExecAuto) do Protheus — referência TDN PCOM04018.
/// Estrutura: aCabec (campos C7_* do cabeçalho) + aItens (campos C7_* por item).
/// A ponte no Protheus (API REST em ADVPL/TL++) recebe este JSON e executa:
///   MSExecAuto({|x,y,z,w| MATA120(x,y,z,w)}, 1, aCabec, aItens, 3)  // 3 = inclusão
/// </summary>
public static class Mata120PayloadBuilder
{
    public static string Build(OrdemCompra ordem)
    {
        var emissao = DateTime.Now.ToString("yyyyMMdd");
        var entrega = (ordem.DataEntrega ?? DateTime.Now.AddDays(7)).ToString("yyyyMMdd");

        var payload = new
        {
            rotina = "MATA120",
            operacao = 3, // inclusão
            aCabec = new Dictionary<string, object?>
            {
                ["C7_FILIAL"] = ordem.Filial,
                ["C7_FORNECE"] = ordem.CodigoFornecedor,
                ["C7_LOJA"] = ordem.LojaFornecedor,
                ["C7_EMISSAO"] = emissao,
                ["C7_CONDPAG"] = ordem.CondicaoPagamento,
                ["C7_CONTATO"] = "INTEGRACAO",
                ["C7_OBS"] = Observacao(ordem)
            },
            aItens = ordem.Itens.Select(i => new Dictionary<string, object?>
            {
                ["C7_ITEM"] = i.Sequencia.ToString("D4"),
                ["C7_PRODUTO"] = i.CodigoProduto,
                ["C7_DESCRI"] = i.DescricaoProtheus ?? i.Descricao,
                ["C7_UM"] = i.Unidade,
                ["C7_QUANT"] = i.Quantidade,
                ["C7_PRECO"] = i.ValorUnitario,
                ["C7_TOTAL"] = i.ValorTotal,
                ["C7_DATPRF"] = entrega,
                ["C7_CC"] = ordem.CentroCusto,
                ["C7_LOCAL"] = ordem.Armazem
            }).ToList()
        };

        return JsonSerializer.Serialize(payload, new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
    }

    private static string Observacao(OrdemCompra ordem)
    {
        var obs = $"REGULARIZACAO NF {ordem.NumeroNota}";
        return string.IsNullOrWhiteSpace(ordem.Observacoes) ? obs : $"{obs} - {ordem.Observacoes}";
    }
}
