namespace IntegracaoProtheusParadigma.Api.Domain;

public enum StatusOrdem
{
    Rascunho,
    CriadaProtheus,
    ErroEnvio
}

/// <summary>
/// Rascunho de ordem de compra gerado a partir da NF recebida sem OC.
/// O comprador completa as pendências na conferência e submete — aí o
/// pedido de compra (SC7) é aberto no Protheus via API.
/// </summary>
public class OrdemCompra
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid NotaFiscalId { get; set; }
    public string? NumeroNota { get; set; }

    /// <summary>Número do pedido no Protheus — preenchido somente após a submissão.</summary>
    public string? NumeroProtheus { get; set; }

    public string Filial { get; set; } = "01";
    public string? CodigoFornecedor { get; set; }
    public string LojaFornecedor { get; set; } = "01";
    public string? CnpjFornecedor { get; set; }
    public string? RazaoSocialFornecedor { get; set; }
    public string? CondicaoPagamento { get; set; }
    public string? CentroCusto { get; set; }
    public string Armazem { get; set; } = "01";
    public DateTime? DataEntrega { get; set; }
    public string? Observacoes { get; set; }

    /// <summary>Arquivo gerado na submissão — payload MATA120 (ExecAuto) para gravar no Protheus.</summary>
    public string? PayloadProtheus { get; set; }

    /// <summary>Último relatório de validação contra a API do Protheus (gerado no upload/monitoramento e na revisão).</summary>
    public RelatorioValidacao? UltimaValidacao { get; set; }

    /// <summary>Reúne todos os requisitos mínimos para o envio automático ao Protheus.</summary>
    public bool ProntaParaEnvioAutomatico =>
        Status == StatusOrdem.Rascunho && Pendencias.Count == 0 && UltimaValidacao?.Aprovado == true;

    public StatusOrdem Status { get; set; } = StatusOrdem.Rascunho;
    public DateTime CriadaEm { get; set; } = DateTime.UtcNow;
    public DateTime? SubmetidaEm { get; set; }
    public string? ProtocoloParadigma { get; set; }
    public string? MensagemEai { get; set; }
    public List<ItemOrdemCompra> Itens { get; set; } = [];

    public decimal ValorTotal => Itens.Count > 0 ? Itens.Sum(i => i.ValorTotal) : ValorTotalNota;
    public decimal ValorTotalNota { get; set; }

    /// <summary>O que falta para poder abrir o pedido no Protheus.</summary>
    public List<string> Pendencias
    {
        get
        {
            var p = new List<string>();
            if (string.IsNullOrEmpty(CodigoFornecedor))
                p.Add("Fornecedor não cadastrado no Protheus (SA2) — cadastrar e informar o código.");
            if (string.IsNullOrEmpty(CondicaoPagamento))
                p.Add("Condição de pagamento não informada.");
            if (string.IsNullOrEmpty(CentroCusto))
                p.Add("Centro de custo não informado.");
            if (Itens.Count == 0)
                p.Add("Nenhum item na ordem — incluir os itens da NF.");
            foreach (var i in Itens.Where(i => !i.Vinculado))
                p.Add($"Item {i.Sequencia} ({i.CodigoProdutoFornecedor}) sem produto vinculado no cadastro (SB1).");
            return p;
        }
    }

    public bool PodeSubmeter => Status == StatusOrdem.Rascunho && Pendencias.Count == 0;
}

public class ItemOrdemCompra
{
    public int Sequencia { get; set; }
    public string CodigoProdutoFornecedor { get; set; } = "";
    public string Descricao { get; set; } = "";

    /// <summary>Código do produto no cadastro Protheus (SB1). Vazio = pendência.</summary>
    public string? CodigoProduto { get; set; }
    public string? DescricaoProtheus { get; set; }

    public string Unidade { get; set; } = "UN";
    public decimal Quantidade { get; set; }
    public decimal ValorUnitario { get; set; }
    public decimal ValorTotal { get; set; }

    public bool Vinculado => !string.IsNullOrEmpty(CodigoProduto);
}
