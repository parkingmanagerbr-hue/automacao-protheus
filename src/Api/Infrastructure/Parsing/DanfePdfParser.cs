using System.Globalization;
using System.Text.RegularExpressions;
using IntegracaoProtheusParadigma.Api.Domain;
using UglyToad.PdfPig;

namespace IntegracaoProtheusParadigma.Api.Infrastructure.Parsing;

/// <summary>
/// Extração best-effort de dados de uma NF em PDF. Suporta:
///  - DANFE (NF-e de mercadoria): localiza a chave de acesso de 44 dígitos e deriva CNPJ/número/série;
///  - NFS-e (nota de serviço municipal): localiza CNPJ do prestador, número e valor total.
/// PDFs sem camada de texto (escaneados) exigiriam OCR — fora do escopo do protótipo.
/// </summary>
public static partial class DanfePdfParser
{
    [GeneratedRegex(@"\b(\d{4}[\s.]?){10}\d{4}\b|\b\d{44}\b")]
    private static partial Regex ChaveAcessoRegex();

    // (?<!\d)/(?!\d) em vez de \b: o texto extraído de PDFs costuma vir colado a letras ("…0001-20CPF/CNPJ")
    [GeneratedRegex(@"(?<!\d)\d{2}\.\d{3}\.\d{3}/\d{4}-\d{2}(?!\d)|(?<!\d)\d{14}(?!\d)")]
    private static partial Regex CnpjRegex();

    [GeneratedRegex(@"N[ºo°]?\.?\s*[:\s]\s*(\d{1,3}(?:\.\d{3})*|\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex NumeroNotaRegex();

    [GeneratedRegex(@"VALOR\s+TOTAL\s+D[AO]\s+(?:NOTA|SERVI[CÇ]OS?)\s*[=:\s]*\s*R?\$?\s*([\d.,]+)", RegexOptions.IgnoreCase)]
    private static partial Regex ValorTotalRegex();

    [GeneratedRegex(@"NFS-?e|Nota\s+Fiscal\s+(?:Eletr[oô]nica\s+)?de\s+Servi[cç]os", RegexOptions.IgnoreCase)]
    private static partial Regex NfseRegex();

    // ex.: "448/NFSE"
    [GeneratedRegex(@"\b(\d{1,12})\s*/\s*NFSE\b", RegexOptions.IgnoreCase)]
    private static partial Regex NumeroNfseBarraRegex();

    // ex.: "00001352586 / A1" (número / série)
    [GeneratedRegex(@"\b(\d{6,12})\s*/\s*[A-Z]\d{0,3}\b")]
    private static partial Regex NumeroSerieNfseRegex();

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

        // 1) DANFE: chave de acesso de 44 dígitos carrega CNPJ, série e número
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

        var ehNfse = nota.ChaveAcesso is null && NfseRegex().IsMatch(texto);

        // 2) CNPJs candidatos: em NFS-e prestador e tomador aparecem em colunas intercaladas,
        //    então não dá para confiar na ordem. Todos os candidatos são confrontados com o
        //    cadastro de fornecedores (SA2) na etapa de enriquecimento — quem estiver lá é o fornecedor.
        if (nota.CnpjEmitente is null)
        {
            nota.CnpjCandidatos = CnpjRegex().Matches(texto)
                .Select(m => new string(m.Value.Where(char.IsDigit).ToArray()))
                .Where(c => c.Length == 14)
                .Distinct()
                .ToList();
            nota.CnpjEmitente = nota.CnpjCandidatos.FirstOrDefault();
        }

        // 3) Número da nota
        if (nota.Numero is null && ehNfse)
        {
            var m = NumeroNfseBarraRegex().Match(texto);
            if (!m.Success) m = NumeroSerieNfseRegex().Match(texto);
            if (m.Success) nota.Numero = m.Groups[1].Value.TrimStart('0');
            nota.Serie ??= "NFSE";
        }
        if (nota.Numero is null)
        {
            var num = NumeroNotaRegex().Match(texto);
            if (num.Success) nota.Numero = num.Groups[1].Value.Replace(".", "");
        }

        // 4) Valor total ("VALOR TOTAL DA NOTA = R$ x" / "VALOR TOTAL DO SERVIÇO: R$ x")
        var valor = ValorTotalRegex().Match(texto);
        if (valor.Success && decimal.TryParse(valor.Groups[1].Value, NumberStyles.Any, new CultureInfo("pt-BR"), out var v))
            nota.ValorTotal = v;

        if (nota.ChaveAcesso is null && nota.CnpjEmitente is null && nota.CnpjCandidatos.Count == 0)
            throw new InvalidDataException("Não foi possível identificar chave de acesso nem CNPJ no PDF. Confirme se o arquivo é um DANFE ou NFS-e.");

        nota.Alertas.Add(ehNfse
            ? "NFS-e (nota de serviço) importada de PDF: confira prestador e valor; inclua o item de serviço na conferência."
            : "Nota importada de PDF (DANFE): itens não são extraídos automaticamente — confira e complemente na tela de conferência. Prefira o XML da NF-e quando disponível.");
        return nota;
    }
}
