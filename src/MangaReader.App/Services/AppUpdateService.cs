using System.Diagnostics;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MangaReader.App.Services;

public sealed record AppUpdateInfo(
    Version LatestVersion,
    string TagName,
    string ReleaseName,
    string ReleaseNotes,
    string? DownloadUrl,
    string? AssetFileName,
    string HtmlUrl,
    bool IsUpdateAvailable);

public sealed class AppUpdateService
{
    private const string RepoOwner = "snowball7311";
    private const string RepoName = "MangaReaderDesktop";
    private const string LatestReleaseUrl = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";

    private readonly HttpClient _http;

    public AppUpdateService()
    {
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("MangaReaderDesktop", CurrentVersionString));
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
    }

    public static Version CurrentVersion
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v is null ? new Version(1, 0, 0) : new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }
    }

    public static string CurrentVersionString => $"{CurrentVersion.Major}.{CurrentVersion.Minor}.{CurrentVersion.Build}";

    public async Task<(AppUpdateInfo? Info, string? Error)> CheckForUpdatesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await _http.GetAsync(LatestReleaseUrl, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                return (null, "Todavía no hay releases publicadas en GitHub.");
            }

            if (!response.IsSuccessStatusCode)
            {
                return (null, $"No se pudo consultar GitHub (HTTP {(int)response.StatusCode}).");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var release = await JsonSerializer.DeserializeAsync<GitHubReleaseDto>(stream, JsonOptions, cancellationToken)
                .ConfigureAwait(false);

            if (release is null || string.IsNullOrWhiteSpace(release.TagName))
            {
                return (null, "La respuesta de GitHub no contiene información de versión válida.");
            }

            var latest = ParseSemVer(release.TagName);
            bool available = latest > CurrentVersion;

            // Preferir el instalador Setup (.exe) generado con Inno Setup.
            var setupAsset = release.Assets?
                .FirstOrDefault(a => a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                                     && a.Name.Contains("Setup", StringComparison.OrdinalIgnoreCase))
                ?? release.Assets?.FirstOrDefault(a => a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));

            var info = new AppUpdateInfo(
                LatestVersion: latest,
                TagName: release.TagName,
                ReleaseName: string.IsNullOrWhiteSpace(release.Name) ? release.TagName : release.Name,
                ReleaseNotes: string.IsNullOrWhiteSpace(release.Body) ? "Sin notas de versión." : release.Body.Trim(),
                DownloadUrl: setupAsset?.BrowserDownloadUrl,
                AssetFileName: setupAsset?.Name,
                HtmlUrl: release.HtmlUrl ?? $"https://github.com/{RepoOwner}/{RepoName}/releases",
                IsUpdateAvailable: available);

            return (info, null);
        }
        catch (TaskCanceledException)
        {
            return (null, "La comprobación de actualizaciones agotó el tiempo de espera.");
        }
        catch (HttpRequestException)
        {
            return (null, "Sin conexión para comprobar actualizaciones.");
        }
        catch (Exception ex)
        {
            return (null, $"Error al comprobar actualizaciones: {ex.Message}");
        }
    }

    public async Task<(bool Ok, string? Error)> DownloadAndRunInstallerAsync(
        AppUpdateInfo update,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(update.DownloadUrl) || string.IsNullOrWhiteSpace(update.AssetFileName))
        {
            return (false, "Esta release no incluye un instalador .exe. Abrí la página del release en GitHub para descargarla.");
        }

        try
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "MangaReaderUpdates");
            Directory.CreateDirectory(tempDir);
            string installerPath = Path.Combine(tempDir, update.AssetFileName);

            using var response = await _http.GetAsync(update.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            long? totalBytes = response.Content.Headers.ContentLength;
            await using (var remoteStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var localFile = File.Create(installerPath))
            {
                var buffer = new byte[81920];
                long totalRead = 0;
                int bytesRead;
                while ((bytesRead = await remoteStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await localFile.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);
                    totalRead += bytesRead;
                    if (totalBytes is > 0)
                    {
                        progress?.Report(Math.Clamp((double)totalRead / totalBytes.Value * 100.0, 0, 100));
                    }
                }
            }

            progress?.Report(100);

            var psi = new ProcessStartInfo
            {
                FileName = installerPath,
                Arguments = "/SILENT /CLOSEAPPLICATIONS /RESTARTAPPLICATIONS /NORESTART",
                UseShellExecute = true
            };

            Process.Start(psi);
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, $"No se pudo descargar o iniciar el instalador: {ex.Message}");
        }
    }

    private static Version ParseSemVer(string tag)
    {
        string cleaned = tag.Trim().TrimStart('v', 'V');
        int dashIdx = cleaned.IndexOf('-');
        if (dashIdx >= 0) cleaned = cleaned[..dashIdx];
        if (Version.TryParse(cleaned, out var parsed))
        {
            return new Version(parsed.Major, Math.Max(0, parsed.Minor), Math.Max(0, parsed.Build));
        }
        return new Version(0, 0, 0);
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private sealed class GitHubReleaseDto
    {
        [JsonPropertyName("tag_name")]
        public string TagName { get; set; } = string.Empty;

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("body")]
        public string? Body { get; set; }

        [JsonPropertyName("html_url")]
        public string? HtmlUrl { get; set; }

        [JsonPropertyName("assets")]
        public List<GitHubAssetDto>? Assets { get; set; }
    }

    private sealed class GitHubAssetDto
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("browser_download_url")]
        public string BrowserDownloadUrl { get; set; } = string.Empty;
    }
}
