using System.Globalization;
using System.Text.RegularExpressions;
using IntegracaoProtheusParadigma.Api.Domain;
using UglyToad.PdfPig;

namespace IntegracaoProtheusParadigma.Api.Infrastructure.Parsing;

/// <summary>
/// Extração best-effort de dados de um DANFE em PDF.
/// Localiza chave de acesso, CNPJ do emitente, número da NF e valor total via regex sobre o texto.
/// PDFs sem camada de texto (escaneados) exigiriam OCR — fora do escopo do protótipo.
/// </summary>
public static partial class DanfePdfParser
{
    [GeneratedRegex(@"\b(\d{4}[\s.]?){10}\d{4}\b|\b\d{44}\b")]
    private static partial Regex ChaveAcessoRegex();

    [GeneratedRegex(@"\b\d{2}\.?\d{3}\.?\d{3}/?\d{4}-?\d{2}\b")]
    private static partial Regex CnpjRegex();

    [GeneratedRegex(@"N[ºo°]?\.?\s*[:\s]\s*(\d{1,3}(?:\.\d{3})*|\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex NumeroNotaRegex();

    [GeneratedRegex(@"VALOR\s+TOTAL\s+DA\s+NOTA\s*[:\s]*\s*R?\$?\s*([\d.,]+)", RegexOptions.IgnoreCase)]
    private static partial Regex ValorTotalRegex();

    public static NotaFiscal Parse(Stream pdf, string nomeArquivo)
    {
        using var ms = new MemoryStream();
        pdf.CopyTo(ms);

        string texto;
        using (var doc = PdfDocument.Open(ms.ToArray()))
        {
            texto = string.Join("\n", doc.GetPages()
                .Select(p => UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor.ContentOrderTextExtractor.GetText(p)));
        }

        if (string.IsNullOrWhiteSpace(texto))
            throw new InvalidDataException("PDF sem camada de texto (provavelmente escaneado). Use o XML da NF-e ou um PDF gerado digitalmente.");

        var nota = new NotaFiscal
        {
            Origem = OrigemArquivo.PdfDanfe,
            NomeArquivo = nomeArquivo
        };

        var chave = ChaveAcessoRegex().Match(texto);
        if (chave.Success)
        {
            var digitos = new string(chave.Value.Where(char.IsDigit).ToArray());
            if (digitos.Length == 44)
            {
                nota.ChaveAcesso = digitos;
                // Chave de acesso: posições 7-20 = CNPJ emitente, 26-34 = número da NF, 23-25 = série
                nota.CnpjEmitente = digitos.Substring(6, 14);
                nota.Serie = int.Parse(digitos.Substring(22, 3)).ToString();
                nota.Numero = int.Parse(digitos.Substring(25, 9)).ToString();
            }
        }

        if (nota.CnpjEmitente is null)
        {
            var cnpj = CnpjRegex().Match(texto);
            if (cnpj.Success)
                nota.CnpjEmitente = new string(cnpj.Value.Where(char.IsDigit).ToArray());
        }

        if (nota.Numero is null)
        {
            var num = NumeroNotaRegex().Match(texto);
            if (num.Success) nota.Numero = num.Groups[1].Value.Replace(".", "");
        }

        var valor = ValorTotalRegex().Match(texto);
        if (valor.Success && decimal.TryParse(valor.Groups[1].Value, NumberStyles.Any, new CultureInfo("pt-BR"), out var v))
            nota.ValorTotal = v;

        if (nota.ChaveAcesso is null && nota.CnpjEmitente is null)
            throw new InvalidDataException("Não foi possível identificar chave de acesso nem CNPJ no PDF. Confirme se o arquivo é um DANFE.");

        nota.Alertas.Add("Nota importada de PDF (DANFE): itens não são extraídos automaticamente — confira e complemente na tela de conferência. Prefira o XML da NF-e quando disponível.");
        return nota;
    }
}
