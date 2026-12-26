using System.Text.Json;

namespace MangaReader.Auth.Configuration;

public sealed class AuthProviderSettings
{
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;
    public string Tenant { get; set; } = "consumers";
    public string AuthorizeEndpoint { get; set; } = string.Empty;
    public string TokenEndpoint { get; set; } = string.Empty;
}

public sealed class AuthConfig
{
    public AuthProviderSettings Microsoft { get; set; } = new();
    public AuthProviderSettings Google { get; set; } = new();
}

public sealed record AuthConfigValidationResult(bool IsValid, string? ErrorMessage);

public static class AuthConfigLoader
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static AuthConfig Load(string configPath)
    {
        if (!File.Exists(configPath))
        {
            return new AuthConfig();
        }

        try
        {
            string json = File.ReadAllText(configPath);
            return JsonSerializer.Deserialize<AuthConfig>(json, JsonOptions) ?? new AuthConfig();
        }
        catch
        {
            return new AuthConfig();
        }
    }

    public static AuthConfigValidationResult ValidateProvider(
        string providerDisplayName,
        AuthProviderSettings? settings,
        bool requireGuidClientId,
        string configPath)
    {
        string id = settings?.ClientId?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(id) || IsPlaceholder(id))
        {
            return new AuthConfigValidationResult(
                false,
                $"{providerDisplayName} no está configurado. Completá el ClientId en:\n{configPath}");
        }

        if (requireGuidClientId && !Guid.TryParse(id, out _))
        {
            return new AuthConfigValidationResult(
                false,
                $"El ClientId de {providerDisplayName} no tiene formato GUID válido.");
        }

        if (string.IsNullOrWhiteSpace(settings?.AuthorizeEndpoint) ||
            string.IsNullOrWhiteSpace(settings?.TokenEndpoint))
        {
            return new AuthConfigValidationResult(
                false,
                $"Faltan AuthorizeEndpoint o TokenEndpoint para {providerDisplayName} en:\n{configPath}");
        }

        if (!Uri.TryCreate(settings.AuthorizeEndpoint, UriKind.Absolute, out _) ||
            !Uri.TryCreate(settings.TokenEndpoint, UriKind.Absolute, out _))
        {
            return new AuthConfigValidationResult(
                false,
                $"Los endpoints OAuth de {providerDisplayName} no son URIs absolutas válidas.");
        }

        return new AuthConfigValidationResult(true, null);
    }

    private static bool IsPlaceholder(string value)
    {
        return value.StartsWith("TU_", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("YOUR_", StringComparison.OrdinalIgnoreCase)
            || value.Contains("REEMPLAZAR", StringComparison.OrdinalIgnoreCase)
            || value.Contains("PLACEHOLDER", StringComparison.OrdinalIgnoreCase);
    }
}
