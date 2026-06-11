namespace IntegracaoProtheusParadigma.Api.Domain;

public enum StatusOrdem
{
    Rascunho,
    EnviadaParadigma,
    ConfirmadaParadigma,
    ErroEnvio
}

public class OrdemCompra
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid NotaFiscalId { get; set; }
    public string Numero { get; set; } = "";
    public string CodigoFornecedor { get; set; } = "";
    public string LojaFornecedor { get; set; } = "01";
    public string RazaoSocialFornecedor { get; set; } = "";
    public string? CondicaoPagamento { get; set; }
    public decimal ValorTotal { get; set; }
    public StatusOrdem Status { get; set; } = StatusOrdem.Rascunho;
    public DateTime CriadaEm { get; set; } = DateTime.UtcNow;
    public DateTime? EnviadaEm { get; set; }
    public string? ProtocoloParadigma { get; set; }
    public string? MensagemEai { get; set; }
    public List<ItemOrdemCompra> Itens { get; set; } = [];
}

public class ItemOrdemCompra
{
    public int Sequencia { get; set; }
    public string CodigoProduto { get; set; } = "";
    public string Descricao { get; set; } = "";
    public string Unidade { get; set; } = "UN";
    public decimal Quantidade { get; set; }
    public decimal ValorUnitario { get; set; }
    public decimal ValorTotal { get; set; }
}
