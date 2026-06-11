using System.Globalization;
using System.Xml.Linq;
using IntegracaoProtheusParadigma.Api.Domain;

namespace IntegracaoProtheusParadigma.Api.Infrastructure.Paradigma;

/// <summary>
/// Monta a mensagem no padrão Mensagem Única / EAI2 (TOTVS) para envio da ordem de compra ao Paradigma.
/// Estrutura baseada no envelope TOTVSMessage do TDN; campos de negócio seguem o pedido de compra (SC7).
/// </summary>
public static class Eai2MessageBuilder
{
    public static string BuildOrdemCompra(OrdemCompra ordem, NotaFiscal nota)
    {
        var inv = CultureInfo.InvariantCulture;

        var itens = new XElement("Items",
            ordem.Itens.Select(i => new XElement("Item",
                new XElement("ItemNum", i.Sequencia.ToString("D4")),
                new XElement("ProductCode", i.CodigoProduto ?? ""),
                new XElement("Description", i.Descricao),
                new XElement("UnitOfMeasure", i.Unidade),
                new XElement("Quantity", i.Quantidade.ToString(inv)),
                new XElement("UnitPrice", i.ValorUnitario.ToString(inv)),
                new XElement("Total", i.ValorTotal.ToString(inv)))));

        var doc = new XDocument(
            new XDeclaration("1.0", "utf-8", null),
            new XElement("TOTVSMessage",
                new XElement("MessageInformation",
                    new XAttribute("version", "2.000"),
                    new XElement("UUID", ordem.Id.ToString()),
                    new XElement("Type", "BusinessMessage"),
                    new XElement("Transaction", "PurchaseOrder"),
                    new XElement("StandardVersion", "1.0"),
                    new XElement("SourceApplication", "MIDDLEWARE-INTEGRACAO"),
                    new XElement("ProductName", "PROTHEUS"),
                    new XElement("GeneratedOn", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss"))),
                new XElement("BusinessMessage",
                    new XElement("BusinessEvent",
                        new XElement("Entity", "PurchaseOrder"),
                        new XElement("Event", "upsert")),
                    new XElement("BusinessContent",
                        new XElement("OrderNumber", ordem.NumeroProtheus ?? ""),
                        new XElement("SupplierCode", ordem.CodigoFornecedor ?? ""),
                        new XElement("SupplierStore", ordem.LojaFornecedor),
                        new XElement("SupplierName", ordem.RazaoSocialFornecedor),
                        new XElement("PaymentTerms", ordem.CondicaoPagamento ?? ""),
                        new XElement("InvoiceRef",
                            new XElement("InvoiceNumber", nota.Numero ?? ""),
                            new XElement("InvoiceSeries", nota.Serie ?? ""),
                            new XElement("AccessKey", nota.ChaveAcesso ?? "")),
                        new XElement("TotalValue", ordem.ValorTotal.ToString(inv)),
                        itens))));

        return doc.Declaration + Environment.NewLine + doc.ToString();
    }
}
