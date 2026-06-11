using IntegracaoProtheusParadigma.Api.Domain;
using IntegracaoProtheusParadigma.Api.Infrastructure;
using IntegracaoProtheusParadigma.Api.Infrastructure.Protheus;

namespace IntegracaoProtheusParadigma.Api.Application;

/// <summary>
/// Confronta o arquivo de saída (payload MATA120) com a API do Protheus, campo a campo:
/// fornecedor (SA2), produtos (SB1), condição de pagamento (SE4), centro de custo (CTT)
/// e consistência aritmética dos totais contra o valor da NF.
/// Usado no upload/monitoramento (sinalização automática) e como gate da submissão.
/// </summary>
public class ValidacaoProtheusService(IProtheusClient protheus, InMemoryStore store)
{
    public async Task<RelatorioValidacao> ValidarAsync(Guid ordemId, CancellationToken ct = default)
    {
        if (!store.Ordens.TryGetValue(ordemId, out var ordem))
            throw new KeyNotFoundException($"Ordem {ordemId} não encontrada.");
        store.Notas.TryGetValue(ordem.NotaFiscalId, out var nota);

        var rel = new RelatorioValidacao { OrdemId = ordem.Id };
        void Add(string campo, string? enviado, string? protheusValor, bool ok, string msg) =>
            rel.Campos.Add(new CampoValidado(campo, enviado, protheusValor, ok, msg));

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

        ordem.UltimaValidacao = rel;
        return rel;
    }

    private static string SoDigitos(string? v) => new([.. (v ?? "").Where(char.IsDigit)]);
}
