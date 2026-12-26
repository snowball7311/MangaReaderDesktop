using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MangaReader.Auth.Providers;

public static class OAuthLoopbackHelper
{
    public static (string CodeVerifier, string CodeChallenge) CreatePkcePair()
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(32);
        string verifier = Base64UrlEncode(bytes);
        byte[] challengeBytes = SHA256.HashData(Encoding.ASCII.GetBytes(verifier));
        string challenge = Base64UrlEncode(challengeBytes);
        return (verifier, challenge);
    }

    public static string CreateState() => Base64UrlEncode(RandomNumberGenerator.GetBytes(16));

    public static int GetAvailableLocalPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    public static async Task<(string? Code, string? Error)> WaitForAuthorizationCodeAsync(
        string authorizeUrl,
        string redirectUriPrefix,
        string expectedState,
        CancellationToken cancellationToken)
    {
        using var http = new HttpListener();
        http.Prefixes.Add(redirectUriPrefix);
        http.Start();

        Process.Start(new ProcessStartInfo
        {
            FileName = authorizeUrl,
            UseShellExecute = true
        });

        using var reg = cancellationToken.Register(() =>
        {
            try { http.Stop(); } catch { }
        });

        HttpListenerContext context;
        try
        {
            context = await http.GetContextAsync().ConfigureAwait(false);
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            return (null, "Inicio de sesión cancelado por el usuario.");
        }

        string? code = context.Request.QueryString["code"];
        string? state = context.Request.QueryString["state"];
        string? error = context.Request.QueryString["error_description"] ?? context.Request.QueryString["error"];

        string html = string.IsNullOrWhiteSpace(error) && !string.IsNullOrWhiteSpace(code)
            ? "<html><body style='font-family:Segoe UI,sans-serif;text-align:center;padding:48px'><h2>Inicio de sesión completado</h2><p>Ya podés cerrar esta pestaña y volver a MangaReader.</p></body></html>"
            : "<html><body style='font-family:Segoe UI,sans-serif;text-align:center;padding:48px'><h2>No se pudo completar el inicio de sesión</h2><p>Volvé a MangaReader para ver el detalle.</p></body></html>";

        byte[] buffer = Encoding.UTF8.GetBytes(html);
        context.Response.ContentType = "text/html; charset=utf-8";
        context.Response.ContentLength64 = buffer.Length;
        await context.Response.OutputStream.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
        context.Response.OutputStream.Close();
        http.Stop();

        if (!string.IsNullOrWhiteSpace(error))
        {
            return (null, error);
        }

        if (!string.Equals(state, expectedState, StringComparison.Ordinal))
        {
            return (null, "Error de validación de seguridad (state inválido).");
        }

        return (code, null);
    }

    public static (string Sub, string Name, string Email) ParseJwtIdentityClaims(string idToken)
    {
        var parts = idToken.Split('.');
        if (parts.Length < 2)
        {
            return (string.Empty, string.Empty, string.Empty);
        }

        string payload = parts[1].Replace('-', '+').Replace('_', '/');
        switch (payload.Length % 4)
        {
            case 2: payload += "=="; break;
            case 3: payload += "="; break;
        }

        byte[] jsonBytes = Convert.FromBase64String(payload);
        using var doc = JsonDocument.Parse(jsonBytes);
        var root = doc.RootElement;

        string sub = root.TryGetProperty("sub", out var subEl) ? subEl.GetString() ?? string.Empty
            : root.TryGetProperty("oid", out var oidEl) ? oidEl.GetString() ?? string.Empty
            : string.Empty;

        string name = root.TryGetProperty("name", out var nameEl) ? nameEl.GetString() ?? string.Empty : string.Empty;
        string email = root.TryGetProperty("email", out var emailEl) ? emailEl.GetString() ?? string.Empty
            : root.TryGetProperty("preferred_username", out var prefEl) ? prefEl.GetString() ?? string.Empty
            : string.Empty;

        return (sub, name, email);
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
