using System.Text.Json;

namespace IntegracaoProtheusParadigma.Api.Infrastructure.Monitor;

public class MonitorPastaConfig
{
    public string? Pasta { get; set; }
    public bool Ativo { get; set; }
    public int IntervaloSegundos { get; set; } = 10;
}

public class MonitorPastaStatus
{
    public bool Ativo { get; set; }
    public string? Pasta { get; set; }
    public int IntervaloSegundos { get; set; }
    public DateTime? UltimaVarredura { get; set; }
    public int ArquivosProcessados { get; set; }
    public int ArquivosComErro { get; set; }
    public List<string> Eventos { get; set; } = [];
}

/// <summary>
/// Configuração do monitoramento de pasta, persistida em App_Data/monitor.json
/// para sobreviver a reinícios do serviço.
/// </summary>
public class MonitorPastaConfigStore
{
    private readonly string _arquivo;
    private readonly Lock _lock = new();
    public MonitorPastaConfig Config { get; private set; } = new();

    public MonitorPastaConfigStore(IWebHostEnvironment env)
    {
        var dir = Path.Combine(env.ContentRootPath, "App_Data");
        Directory.CreateDirectory(dir);
        _arquivo = Path.Combine(dir, "monitor.json");
        if (File.Exists(_arquivo))
            Config = JsonSerializer.Deserialize<MonitorPastaConfig>(File.ReadAllText(_arquivo)) ?? new();
    }

    public void Atualizar(MonitorPastaConfig nova)
    {
        if (nova.Ativo)
        {
            if (string.IsNullOrWhiteSpace(nova.Pasta))
                throw new InvalidOperationException("Informe a pasta a monitorar.");
            if (!Path.IsPathFullyQualified(nova.Pasta))
                throw new InvalidOperationException("Informe o caminho completo da pasta (ex.: C:\\NotasRecebidas).");
            if (!Directory.Exists(nova.Pasta))
                throw new InvalidOperationException($"A pasta '{nova.Pasta}' não existe ou não está acessível.");
        }
        nova.IntervaloSegundos = Math.Clamp(nova.IntervaloSegundos, 5, 3600);

        lock (_lock)
        {
            Config = nova;
            File.WriteAllText(_arquivo, JsonSerializer.Serialize(nova, new JsonSerializerOptions { WriteIndented = true }));
        }
    }
}
