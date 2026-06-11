using System.Globalization;
using System.Xml.Linq;
using IntegracaoProtheusParadigma.Api.Domain;

namespace IntegracaoProtheusParadigma.Api.Infrastructure.Parsing;

/// <summary>
/// Parser do XML da NF-e (layout nacional 4.00). Aceita tanto nfeProc quanto NFe como raiz.
/// </summary>
public static class NfeXmlParser
{
    private static readonly XNamespace Ns = "http://www.portalfiscal.inf.br/nfe";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static NotaFiscal Parse(Stream xml, string nomeArquivo)
    {
        var doc = XDocument.Load(xml);
        var infNFe = doc.Descendants(Ns + "infNFe").FirstOrDefault()
            ?? throw new InvalidDataException("XML não contém o elemento infNFe — não parece ser uma NF-e válida.");

        var ide = infNFe.Element(Ns + "ide");
        var emit = infNFe.Element(Ns + "emit");
        var dest = infNFe.Element(Ns + "dest");
        var total = infNFe.Element(Ns + "total")?.Element(Ns + "ICMSTot");

        var nota = new NotaFiscal
        {
            Origem = OrigemArquivo.XmlNfe,
            NomeArquivo = nomeArquivo,
            ChaveAcesso = infNFe.Attribute("Id")?.Value.Replace("NFe", ""),
            Numero = ide?.Element(Ns + "nNF")?.Value,
            Serie = ide?.Element(Ns + "serie")?.Value,
            NaturezaOperacao = ide?.Element(Ns + "natOp")?.Value,
            DataEmissao = ParseData(ide?.Element(Ns + "dhEmi")?.Value ?? ide?.Element(Ns + "dEmi")?.Value),
            CnpjEmitente = emit?.Element(Ns + "CNPJ")?.Value,
            NomeEmitente = emit?.Element(Ns + "xNome")?.Value,
            CnpjDestinatario = dest?.Element(Ns + "CNPJ")?.Value,
            ValorTotal = ParseDecimal(total?.Element(Ns + "vNF")?.Value)
        };

        foreach (var det in infNFe.Elements(Ns + "det"))
        {
            var prod = det.Element(Ns + "prod");
            if (prod is null) continue;
            nota.Itens.Add(new ItemNotaFiscal
            {
                Sequencia = int.TryParse(det.Attribute("nItem")?.Value, out var n) ? n : nota.Itens.Count + 1,
                CodigoProdutoFornecedor = prod.Element(Ns + "cProd")?.Value ?? "",
                Descricao = prod.Element(Ns + "xProd")?.Value ?? "",
                Ncm = prod.Element(Ns + "NCM")?.Value,
                Cfop = prod.Element(Ns + "CFOP")?.Value,
                Unidade = prod.Element(Ns + "uCom")?.Value ?? "UN",
                Quantidade = ParseDecimal(prod.Element(Ns + "qCom")?.Value),
                ValorUnitario = ParseDecimal(prod.Element(Ns + "vUnCom")?.Value),
                ValorTotal = ParseDecimal(prod.Element(Ns + "vProd")?.Value)
            });
        }

        return nota;
    }

    private static decimal ParseDecimal(string? v) =>
        decimal.TryParse(v, NumberStyles.Any, Inv, out var d) ? d : 0m;

    private static DateTime? ParseData(string? v) =>
        DateTime.TryParse(v, Inv, DateTimeStyles.AdjustToUniversal, out var d) ? d : null;
}
