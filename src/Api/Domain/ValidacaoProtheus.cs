namespace IntegracaoProtheusParadigma.Api.Domain;

/// <summary>
/// Resultado da validação do arquivo de saída (payload MATA120) contra a API do Protheus:
/// cada campo enviado é confrontado com o que existe nos cadastros (SA2, SB1, SE4, CTT)
/// antes da gravação, evitando rejeição do ExecAuto.
/// </summary>
public class RelatorioValidacao
{
    public Guid OrdemId { get; set; }
    public DateTime GeradoEm { get; set; } = DateTime.UtcNow;
    public List<CampoValidado> Campos { get; set; } = [];
    public bool Aprovado => Campos.All(c => c.Ok);
    public int Falhas => Campos.Count(c => !c.Ok);
}

public record CampoValidado(
    string Campo,            // ex.: C7_FORNECE, C7_PRODUTO (item 0001)
    string? ValorEnviado,    // o que vai no arquivo MATA120
    string? ValorProtheus,   // o que a API do Protheus retornou
    bool Ok,
    string Mensagem);
