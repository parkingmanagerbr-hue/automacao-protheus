using System.Text.Json;
using System.Text.RegularExpressions;
using IntegracaoProtheusParadigma.Api.Domain;

namespace IntegracaoProtheusParadigma.Api.Infrastructure.Seguranca;

/// <summary>
/// Repositório de usuários persistido em arquivo JSON (App_Data/usuarios.json),
/// com hash de senha PBKDF2 e bloqueio por tentativas de login falhas.
/// Em produção: tabela própria ou integração com TOTVS Identity / AD.
/// </summary>
public partial class UsuarioStore
{
    private const int MaxFalhas = 5;
    private static readonly TimeSpan TempoBloqueio = TimeSpan.FromMinutes(15);

    private readonly string _arquivo;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly ILogger<UsuarioStore> _logger;
    private List<Usuario> _usuarios = [];

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"^[a-zA-Z0-9._-]{3,40}$")]
    private static partial Regex LoginRegex();

    public UsuarioStore(IWebHostEnvironment env, ILogger<UsuarioStore> logger)
    {
        _logger = logger;
        var dir = Path.Combine(env.ContentRootPath, "App_Data");
        Directory.CreateDirectory(dir);
        _arquivo = Path.Combine(dir, "usuarios.json");
        if (File.Exists(_arquivo))
            _usuarios = JsonSerializer.Deserialize<List<Usuario>>(File.ReadAllText(_arquivo)) ?? [];
    }

    public bool ExisteAlgumUsuario => _usuarios.Count > 0;

    public Usuario? BuscarPorLogin(string login) =>
        _usuarios.FirstOrDefault(u => u.Login.Equals(login.Trim(), StringComparison.OrdinalIgnoreCase));

    public IEnumerable<object> Listar() =>
        _usuarios.Select(u => new { u.Id, u.Nome, u.Email, u.Login, u.Perfil, u.CriadoEm, u.UltimoLogin });

    public async Task<Usuario> CriarAsync(string nome, string email, string login, string senha, string perfil)
    {
        if (string.IsNullOrWhiteSpace(nome)) throw new InvalidOperationException("Nome é obrigatório.");
        if (!EmailRegex().IsMatch(email ?? "")) throw new InvalidOperationException("E-mail inválido.");
        if (!LoginRegex().IsMatch(login ?? "")) throw new InvalidOperationException("Login inválido: use 3-40 caracteres (letras, números, ponto, hífen, sublinhado).");
        if (SenhaHasher.ValidarPolitica(senha ?? "") is string erro) throw new InvalidOperationException(erro);
        if (perfil is not ("Admin" or "Comprador")) throw new InvalidOperationException("Perfil inválido.");
        if (BuscarPorLogin(login!) is not null) throw new InvalidOperationException("Login já cadastrado.");

        var usuario = new Usuario
        {
            Nome = nome.Trim(),
            Email = email!.Trim().ToLowerInvariant(),
            Login = login!.Trim().ToLowerInvariant(),
            SenhaHash = SenhaHasher.Hash(senha!),
            Perfil = perfil
        };

        await _lock.WaitAsync();
        try
        {
            _usuarios.Add(usuario);
            await SalvarAsync();
        }
        finally { _lock.Release(); }

        _logger.LogInformation("Usuário {Login} ({Perfil}) criado", usuario.Login, usuario.Perfil);
        return usuario;
    }

    /// <summary>Autentica e aplica lockout. Retorna o usuário ou null (mensagem genérica para o chamador).</summary>
    public async Task<Usuario?> AutenticarAsync(string login, string senha)
    {
        var usuario = BuscarPorLogin(login);

        // Mesmo custo computacional quando o usuário não existe (evita enumeração por timing)
        if (usuario is null)
        {
            SenhaHasher.Verificar(senha, SenhaHasher.Hash("dummy-password-1"));
            _logger.LogWarning("Tentativa de login com usuário inexistente: {Login}", login);
            return null;
        }

        if (usuario.BloqueadoAte is DateTime bloqueio && bloqueio > DateTime.UtcNow)
        {
            _logger.LogWarning("Login bloqueado para {Login} até {Ate}", usuario.Login, bloqueio);
            return null;
        }

        if (!SenhaHasher.Verificar(senha, usuario.SenhaHash))
        {
            usuario.FalhasLogin++;
            if (usuario.FalhasLogin >= MaxFalhas)
            {
                usuario.BloqueadoAte = DateTime.UtcNow.Add(TempoBloqueio);
                usuario.FalhasLogin = 0;
                _logger.LogWarning("Usuário {Login} bloqueado por {Min} min após {Max} falhas", usuario.Login, TempoBloqueio.TotalMinutes, MaxFalhas);
            }
            await PersistirAsync();
            return null;
        }

        usuario.FalhasLogin = 0;
        usuario.BloqueadoAte = null;
        usuario.UltimoLogin = DateTime.UtcNow;
        await PersistirAsync();
        _logger.LogInformation("Login bem-sucedido: {Login}", usuario.Login);
        return usuario;
    }

    private async Task PersistirAsync()
    {
        await _lock.WaitAsync();
        try { await SalvarAsync(); }
        finally { _lock.Release(); }
    }

    private Task SalvarAsync() =>
        File.WriteAllTextAsync(_arquivo, JsonSerializer.Serialize(_usuarios, new JsonSerializerOptions { WriteIndented = true }));
}
