namespace IntegracaoProtheusParadigma.Api.Domain;

public enum StatusNota
{
    Recebida,
    EmConferencia,
    Conferida,
    OrdemGerada,
    Erro
}

public enum OrigemArquivo
{
    XmlNfe,
    PdfDanfe
}

public class NotaFiscal
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string? ChaveAcesso { get; set; }
    public string? Numero { get; set; }
    public string? Serie { get; set; }
    public DateTime? DataEmissao { get; set; }
    public string? CnpjEmitente { get; set; }

    /// <summary>CNPJs encontrados no PDF (NFS-e mistura prestador e tomador) — resolvidos contra o SA2.</summary>
    public List<string> CnpjCandidatos { get; set; } = [];
    public string? NomeEmitente { get; set; }
    public string? CnpjDestinatario { get; set; }
    public decimal ValorTotal { get; set; }
    public string? NaturezaOperacao { get; set; }
    public OrigemArquivo Origem { get; set; }
    public string NomeArquivo { get; set; } = "";
    public StatusNota Status { get; set; } = StatusNota.Recebida;
    public DateTime RecebidaEm { get; set; } = DateTime.UtcNow;
    public List<ItemNotaFiscal> Itens { get; set; } = [];

    // Enriquecimento via Protheus
    public FornecedorProtheus? Fornecedor { get; set; }
    public bool PossuiOrdemCompra { get; set; }
    public string? NumeroOrdemExistente { get; set; }
    public List<string> Alertas { get; set; } = [];
}

public class ItemNotaFiscal
{
    public int Sequencia { get; set; }
    public string CodigoProdutoFornecedor { get; set; } = "";
    public string Descricao { get; set; } = "";
    public string? Ncm { get; set; }
    public string? Cfop { get; set; }
    public string Unidade { get; set; } = "UN";
    public decimal Quantidade { get; set; }
    public decimal ValorUnitario { get; set; }
    public decimal ValorTotal { get; set; }

    // Vínculo com cadastro Protheus (SB1)
    public string? CodigoProdutoProtheus { get; set; }
    public string? DescricaoProtheus { get; set; }
    public bool ProdutoVinculado => !string.IsNullOrEmpty(CodigoProdutoProtheus);
}

public class FornecedorProtheus
{
    public string Codigo { get; set; } = "";
    public string Loja { get; set; } = "01";
    public string Cnpj { get; set; } = "";
    public string RazaoSocial { get; set; } = "";
    public string? CondicaoPagamento { get; set; }
    public string? DescricaoCondicao { get; set; }
    public bool FornecedorRecorrente { get; set; }
}
