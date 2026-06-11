using IntegracaoProtheusParadigma.Api.Application;

namespace IntegracaoProtheusParadigma.Api.Infrastructure.Monitor;

/// <summary>
/// Agente em segundo plano que vigia a pasta configurada pelo usuário:
///  1. detecta arquivos novos (*.xml, *.pdf);
///  2. importa cada um (parse + validações Protheus + rascunho da ordem);
///  3. se a nota reunir todos os requisitos mínimos e o envio automático estiver
///     habilitado, envia direto para a API do Protheus; caso contrário sinaliza
///     a nota para revisão manual;
///  4. move o arquivo para 'processados' ou 'erros' (não reprocessa).
/// </summary>
public class PastaMonitorService(
    MonitorPastaConfigStore configStore,
    IServiceScopeFactory scopeFactory,
    IConfiguration appConfig,
    ILogger<PastaMonitorService> logger) : BackgroundService
{
    private static readonly string[] ExtensoesAceitas = [".xml", ".pdf"];
    public MonitorPastaStatus Status { get; } = new();

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        logger.LogInformation("Agente de monitoramento de pasta iniciado");
        while (!ct.IsCancellationRequested)
        {
            var cfg = configStore.Config;
            Status.Ativo = cfg.Ativo;
            Status.Pasta = cfg.Pasta;
            Status.IntervaloSegundos = cfg.IntervaloSegundos;

            if (cfg.Ativo && !string.IsNullOrWhiteSpace(cfg.Pasta) && Directory.Exists(cfg.Pasta))
            {
                try { await VarrerAsync(cfg.Pasta!, ct); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Erro na varredura da pasta {Pasta}", cfg.Pasta);
                    RegistrarEvento($"Erro na varredura: {ex.Message}");
                }
                Status.UltimaVarredura = DateTime.UtcNow;
            }

            try { await Task.Delay(TimeSpan.FromSeconds(Math.Max(5, cfg.IntervaloSegundos)), ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task VarrerAsync(string pasta, CancellationToken ct)
    {
        var arquivos = Directory.EnumerateFiles(pasta)
            .Where(f => ExtensoesAceitas.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .OrderBy(File.GetCreationTimeUtc)
            .ToList();

        foreach (var caminho in arquivos)
        {
            ct.ThrowIfCancellationRequested();
            var nome = Path.GetFileName(caminho);
            try
            {
                // Arquivo ainda sendo copiado fica para a próxima varredura
                await using var stream = new FileStream(caminho, FileMode.Open, FileAccess.Read, FileShare.Read);

                using var scope = scopeFactory.CreateScope();
                var processar = scope.ServiceProvider.GetRequiredService<ProcessarNotaService>();
                var (nota, rascunho) = await processar.ProcessarAsync(stream, nome, ct);

                stream.Close();
                Mover(caminho, pasta, "processados");
                Status.ArquivosProcessados++;

                if (rascunho.Status == Domain.StatusOrdem.CriadaProtheus)
                    RegistrarEvento($"{nome}: NF {nota.Numero} importada e pedido {rascunho.NumeroProtheus} criado AUTOMATICAMENTE no Protheus.");
                else if (rascunho.ProntaParaEnvioAutomatico)
                    RegistrarEvento($"{nome}: NF {nota.Numero} importada — APTA para envio automático (envio ao Protheus desabilitado: {MotivoEnvioDesligado()}).");
                else
                    RegistrarEvento($"{nome}: NF {nota.Numero} importada — {rascunho.Pendencias.Count + (rascunho.UltimaValidacao?.Falhas ?? 0)} requisito(s) pendente(s), sinalizada para revisão.");
            }
            catch (IOException)
            {
                // em uso/copiando — tenta na próxima varredura
                logger.LogDebug("Arquivo {Nome} em uso, aguardando próxima varredura", nome);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Status.ArquivosComErro++;
                Mover(caminho, pasta, "erros");
                RegistrarEvento($"{nome}: ERRO — {ex.Message}");
                logger.LogWarning(ex, "Falha ao processar {Nome}", nome);
            }
        }
    }

    private string MotivoEnvioDesligado() =>
        appConfig.GetValue("Protheus:EnvioAutomatico", false) ? "?" : "aguardando conexão com o Protheus";

    private static void Mover(string caminho, string pasta, string subpasta)
    {
        var destinoDir = Path.Combine(pasta, subpasta);
        Directory.CreateDirectory(destinoDir);
        var destino = Path.Combine(destinoDir, Path.GetFileName(caminho));
        if (File.Exists(destino))
            destino = Path.Combine(destinoDir,
                $"{Path.GetFileNameWithoutExtension(caminho)}_{DateTime.UtcNow:yyyyMMddHHmmssfff}{Path.GetExtension(caminho)}");
        File.Move(caminho, destino);
    }

    private void RegistrarEvento(string mensagem)
    {
        var linha = $"{DateTime.Now:dd/MM HH:mm:ss} — {mensagem}";
        lock (Status.Eventos)
        {
            Status.Eventos.Insert(0, linha);
            if (Status.Eventos.Count > 50) Status.Eventos.RemoveAt(Status.Eventos.Count - 1);
        }
        logger.LogInformation("Monitor: {Mensagem}", mensagem);
    }
}
