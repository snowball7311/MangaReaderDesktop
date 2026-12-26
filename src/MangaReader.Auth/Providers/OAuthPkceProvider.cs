using System.Text.Json;
using MangaReader.Auth.Configuration;
using MangaReader.Core.Abstractions;
using MangaReader.Core.Enums;
using MangaReader.Core.Models;

namespace MangaReader.Auth.Providers;

public sealed class OAuthPkceProvider : IAuthProvider
{
    private static readonly HttpClient Http = new();
    private readonly AuthProviderType _providerType;
    private readonly string _providerDisplayName;
    private readonly bool _requireGuidClientId;
    private readonly string _configPath;
    private readonly Func<AuthConfig, AuthProviderSettings> _selector;

    public AuthProviderType ProviderType => _providerType;

    public OAuthPkceProvider(
        AuthProviderType providerType,
        string providerDisplayName,
        bool requireGuidClientId,
        string configPath,
        Func<AuthConfig, AuthProviderSettings> selector)
    {
        _providerType = providerType;
        _providerDisplayName = providerDisplayName;
        _requireGuidClientId = requireGuidClientId;
        _configPath = configPath;
        _selector = selector;
    }

    public async Task<AuthResult> SignInAsync(CancellationToken cancellationToken = default)
    {
        var config = AuthConfigLoader.Load(_configPath);
        var settings = _selector(config);
        var validation = AuthConfigLoader.ValidateProvider(_providerDisplayName, settings, _requireGuidClientId, _configPath);
        if (!validation.IsValid)
        {
            return new AuthResult(false, ErrorMessage: validation.ErrorMessage);
        }

        try
        {
            int port = OAuthLoopbackHelper.GetAvailableLocalPort();
            string redirectPrefix = new UriBuilder("http", "127.0.0.1", port, "/callback/").Uri.ToString();
            var (codeVerifier, codeChallenge) = OAuthLoopbackHelper.CreatePkcePair();
            string state = OAuthLoopbackHelper.CreateState();

            string query =
                $"client_id={Uri.EscapeDataString(settings.ClientId.Trim())}" +
                $"&response_type=code" +
                $"&redirect_uri={Uri.EscapeDataString(redirectPrefix)}" +
                $"&scope={Uri.EscapeDataString("openid profile email https://www.googleapis.com/auth/drive.appdata")}" +
                $"&state={Uri.EscapeDataString(state)}" +
                $"&code_challenge={Uri.EscapeDataString(codeChallenge)}" +
                $"&code_challenge_method=S256" +
                $"&access_type=offline" +
                $"&prompt=consent select_account";

            string authorizeUrl = $"{settings.AuthorizeEndpoint}?{query}";

            var (code, authError) = await OAuthLoopbackHelper.WaitForAuthorizationCodeAsync(
                authorizeUrl, redirectPrefix, state, cancellationToken).ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(authError) || string.IsNullOrWhiteSpace(code))
            {
                return new AuthResult(false, ErrorMessage: authError ?? "No se recibió el código de autorización.");
            }

            var formFields = new Dictionary<string, string>
            {
                ["client_id"] = settings.ClientId.Trim(),
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["redirect_uri"] = redirectPrefix,
                ["code_verifier"] = codeVerifier
            };

            // Google exige client_secret para clientes de tipo Desktop app incluso con PKCE.
            if (!string.IsNullOrWhiteSpace(settings.ClientSecret))
            {
                formFields["client_secret"] = settings.ClientSecret.Trim();
            }

            using var content = new FormUrlEncodedContent(formFields);

            using var response = await Http.PostAsync(settings.TokenEndpoint, content, cancellationToken).ConfigureAwait(false);
            string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                string detail = TryExtractOAuthError(body);
                return new AuthResult(
                    false,
                    ErrorMessage: $"Error al intercambiar el token ({(int)response.StatusCode}): {detail}");
            }

            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            string accessToken = root.TryGetProperty("access_token", out var atEl) ? atEl.GetString() ?? string.Empty : string.Empty;
            string? refreshToken = root.TryGetProperty("refresh_token", out var rtEl) ? rtEl.GetString() : null;
            string idToken = root.TryGetProperty("id_token", out var idEl) ? idEl.GetString() ?? string.Empty : string.Empty;
            int expiresIn = root.TryGetProperty("expires_in", out var exEl) && exEl.TryGetInt32(out int secs) ? secs : 3600;

            var (sub, name, email) = OAuthLoopbackHelper.ParseJwtIdentityClaims(idToken);
            if (string.IsNullOrWhiteSpace(sub))
            {
                return new AuthResult(false, ErrorMessage: "El proveedor no devolvió un identificador de usuario válido.");
            }

            var tokens = new AuthSessionTokens
            {
                Provider = _providerType,
                SubjectId = sub,
                DisplayName = string.IsNullOrWhiteSpace(name) ? (string.IsNullOrWhiteSpace(email) ? _providerDisplayName : email) : name,
                Email = email,
                AccessToken = accessToken,
                RefreshToken = refreshToken,
                ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(expiresIn)
            };

            return new AuthResult(true, Tokens: tokens);
        }
        catch (Exception ex)
        {
            return new AuthResult(false, ErrorMessage: $"No se pudo iniciar sesión con {_providerDisplayName}: {ex.Message}");
        }
    }

    private static string TryExtractOAuthError(string responseBody)
    {
        if (string.IsNullOrWhiteSpace(responseBody))
        {
            return "Sin detalle adicional del servidor.";
        }

        try
        {
            using var doc = JsonDocument.Parse(responseBody);
            var root = doc.RootElement;
            string err = root.TryGetProperty("error", out var errEl) ? errEl.GetString() ?? string.Empty : string.Empty;
            string desc = root.TryGetProperty("error_description", out var descEl) ? descEl.GetString() ?? string.Empty : string.Empty;

            if (!string.IsNullOrWhiteSpace(err) && !string.IsNullOrWhiteSpace(desc))
            {
                return $"{err} — {desc}";
            }

            return !string.IsNullOrWhiteSpace(desc) ? desc : (!string.IsNullOrWhiteSpace(err) ? err : responseBody);
        }
        catch
        {
            return responseBody;
        }
    }
}
