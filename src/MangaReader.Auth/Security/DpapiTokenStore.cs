using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MangaReader.Core.Abstractions;
using MangaReader.Core.Models;

namespace MangaReader.Auth.Security;

/// <summary>
/// Almacena tokens OAuth cifrados con Windows DPAPI (DataProtectionScope.CurrentUser).
/// IMPORTANTE: DPAPI protege los tokens frente a otros usuarios de Windows, pero NO cifra
/// las bases de datos SQLite ni protege frente a alguien con acceso a la misma sesión abierta.
/// </summary>
public sealed class DpapiTokenStore : ITokenStore
{
    private readonly string _tokensDirectory;

    public DpapiTokenStore(string tokensDirectory)
    {
        _tokensDirectory = tokensDirectory;
        Directory.CreateDirectory(_tokensDirectory);
    }

    public async Task SaveAsync(Guid profileId, AuthSessionTokens tokens, CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("El almacenamiento DPAPI solo está disponible en Windows.");
        }

        Directory.CreateDirectory(_tokensDirectory);
        string json = JsonSerializer.Serialize(tokens);
        byte[] plainBytes = Encoding.UTF8.GetBytes(json);
        byte[] protectedBytes = ProtectWindows(plainBytes);

        string path = GetTokenFilePath(profileId);
        await File.WriteAllBytesAsync(path, protectedBytes, cancellationToken).ConfigureAwait(false);
    }

    public async Task<AuthSessionTokens?> LoadAsync(Guid profileId, CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        string path = GetTokenFilePath(profileId);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            byte[] protectedBytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            byte[] plainBytes = UnprotectWindows(protectedBytes);
            string json = Encoding.UTF8.GetString(plainBytes);
            return JsonSerializer.Deserialize<AuthSessionTokens>(json);
        }
        catch
        {
            return null;
        }
    }

    public Task DeleteAsync(Guid profileId, CancellationToken cancellationToken = default)
    {
        string path = GetTokenFilePath(profileId);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    private string GetTokenFilePath(Guid profileId) =>
        Path.Combine(_tokensDirectory, $"{profileId:N}.token.bin");

    [SupportedOSPlatform("windows")]
    private static byte[] ProtectWindows(byte[] plainBytes) =>
        ProtectedData.Protect(plainBytes, optionalEntropy: null, DataProtectionScope.CurrentUser);

    [SupportedOSPlatform("windows")]
    private static byte[] UnprotectWindows(byte[] protectedBytes) =>
        ProtectedData.Unprotect(protectedBytes, optionalEntropy: null, DataProtectionScope.CurrentUser);
}

public sealed class UnencryptedDatabaseNoticeProvider : IDatabaseEncryptionProvider
{
    public bool IsEncryptionEnabled => false;
    public string Description =>
        "Bases SQLite separadas físicamente por perfil (sin cifrado SQLCipher todavía). " +
        "Los tokens de autenticación sí están protegidos con Windows DPAPI.";
}
