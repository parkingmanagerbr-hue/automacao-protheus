using System.Collections.Concurrent;
using IntegracaoProtheusParadigma.Api.Domain;

namespace IntegracaoProtheusParadigma.Api.Infrastructure;

/// <summary>
/// Persistência em memória para o protótipo. Em produção: SQL Server com
/// log de mensagens, controle de idempotência e rastreabilidade (vide análise técnica, seção 6).
/// </summary>
public class InMemoryStore
{
    public ConcurrentDictionary<Guid, NotaFiscal> Notas { get; } = new();
    public ConcurrentDictionary<Guid, OrdemCompra> Ordens { get; } = new();

    public bool ChaveJaImportada(string? chaveAcesso) =>
        chaveAcesso is not null && Notas.Values.Any(n => n.ChaveAcesso == chaveAcesso);
}
