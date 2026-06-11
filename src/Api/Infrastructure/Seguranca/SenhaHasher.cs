using System.Security.Cryptography;

namespace IntegracaoProtheusParadigma.Api.Infrastructure.Seguranca;

/// <summary>
/// Hash de senha com PBKDF2 (SHA-256, 100k iterações, salt de 16 bytes por usuário).
/// Formato armazenado: {iteracoes}.{saltBase64}.{hashBase64}.
/// Comparação em tempo constante para evitar timing attacks.
/// </summary>
public static class SenhaHasher
{
    private const int Iteracoes = 100_000;
    private const int TamanhoSalt = 16;
    private const int TamanhoHash = 32;

    public static string Hash(string senha)
    {
        var salt = RandomNumberGenerator.GetBytes(TamanhoSalt);
        var hash = Rfc2898DeriveBytes.Pbkdf2(senha, salt, Iteracoes, HashAlgorithmName.SHA256, TamanhoHash);
        return $"{Iteracoes}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(hash)}";
    }

    public static bool Verificar(string senha, string armazenado)
    {
        var partes = armazenado.Split('.');
        if (partes.Length != 3 || !int.TryParse(partes[0], out var iteracoes)) return false;
        var salt = Convert.FromBase64String(partes[1]);
        var esperado = Convert.FromBase64String(partes[2]);
        var calculado = Rfc2898DeriveBytes.Pbkdf2(senha, salt, iteracoes, HashAlgorithmName.SHA256, esperado.Length);
        return CryptographicOperations.FixedTimeEquals(calculado, esperado);
    }

    /// <summary>Política de senha: mínimo 10 caracteres, com letra e número.</summary>
    public static string? ValidarPolitica(string senha) =>
        senha.Length < 10 ? "A senha deve ter pelo menos 10 caracteres."
        : !senha.Any(char.IsLetter) || !senha.Any(char.IsDigit) ? "A senha deve conter letras e números."
        : null;
}
