namespace IntegracaoProtheusParadigma.Api.Domain;

public class Usuario
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Nome { get; set; } = "";
    public string Email { get; set; } = "";
    public string Login { get; set; } = "";
    public string SenhaHash { get; set; } = "";
    public string Perfil { get; set; } = "Comprador"; // Admin | Comprador
    public DateTime CriadoEm { get; set; } = DateTime.UtcNow;
    public int FalhasLogin { get; set; }
    public DateTime? BloqueadoAte { get; set; }
    public DateTime? UltimoLogin { get; set; }
}
