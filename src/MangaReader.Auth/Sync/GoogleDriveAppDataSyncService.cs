using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MangaReader.Core.Enums;
using MangaReader.Core.Models;
using MangaReader.Core.Sync;

namespace MangaReader.Auth.Sync;

// Contrato plano v1 compartido con MangaReaderIOS (mangareader_sync_v1.json).
public sealed class SyncStarredPageDto
{
    public string Id { get; set; } = string.Empty;
    public string VolumeId { get; set; } = string.Empty;
    public string FileHash { get; set; } = string.Empty;
    public string? ContentHash { get; set; }
    public string SeriesTitle { get; set; } = string.Empty;
    public string? VolumeLabel { get; set; }
    public int PageIndex { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public DateTimeOffset? DeletedAtUtc { get; set; }
    public string LastModifiedByDeviceId { get; set; } = string.Empty;
    public long SyncVersion { get; set; } = 1;
}

public sealed class SyncPayloadV1
{
    public int SchemaVersion { get; set; } = 1;
    public string DeviceId { get; set; } = string.Empty;
    public DateTimeOffset GeneratedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public List<SyncCollectionDto> Collections { get; set; } = [];
    public List<SyncSeriesDto> Series { get; set; } = [];
    public List<SyncVolumeDto> Volumes { get; set; } = [];
    public List<SyncReadingProgressDto> Progress { get; set; } = [];
    public List<SyncReadingSessionDto> Sessions { get; set; } = [];
    public List<SyncStarredPageDto> StarredPages { get; set; } = [];
}

public sealed class SyncCollectionDto
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? ParentCollectionId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public DateTimeOffset? DeletedAtUtc { get; set; }
    public string LastModifiedByDeviceId { get; set; } = string.Empty;
    public long SyncVersion { get; set; }
}

public sealed class SyncSeriesDto
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? CollectionId { get; set; }
    public string DefaultDirection { get; set; } = "RTL"; // "RTL" | "LTR"
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public DateTimeOffset? DeletedAtUtc { get; set; }
    public string LastModifiedByDeviceId { get; set; } = string.Empty;
    public long SyncVersion { get; set; }
}

public sealed class SyncVolumeDto
{
    public string Id { get; set; } = string.Empty;
    public string SeriesId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public double DisplayOrder { get; set; }
    public string? VolumeLabel { get; set; }
    public string FileHash { get; set; } = string.Empty; // SHA-256 binario minúsculas
    public string ContentHash { get; set; } = string.Empty; // SHA-256 normalizado de páginas
    public List<string>? PerceptualHashes { get; set; } // dHash 64-bit hex muestreado
    public string Format { get; set; } = "UNKNOWN";      // "CBZ" | "CBR" | "PDF" | "UNKNOWN"
    public int PageCount { get; set; }
    public bool NeedsOrderReview { get; set; }
    public bool IsMissing { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public DateTimeOffset? DeletedAtUtc { get; set; }
    public string LastModifiedByDeviceId { get; set; } = string.Empty;
    public long SyncVersion { get; set; }
}

public sealed class SyncReadingProgressDto
{
    public string Id { get; set; } = string.Empty;
    public string VolumeId { get; set; } = string.Empty;
    public string FileHash { get; set; } = string.Empty;
    public string ContentHash { get; set; } = string.Empty;
    public int LastPageIndex { get; set; }
    public int HighestPageReached { get; set; }
    public int TotalPages { get; set; }
    public double CompletionPercent { get; set; }
    public bool IsStarted { get; set; }
    public DateTimeOffset? FirstValidReadAtUtc { get; set; }
    public DateTimeOffset? LastReadAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public DateTimeOffset? DeletedAtUtc { get; set; }
    public string LastModifiedByDeviceId { get; set; } = string.Empty;
    public long SyncVersion { get; set; }
}

public sealed class SyncReadingSessionDto
{
    public string Id { get; set; } = string.Empty;
    public string VolumeId { get; set; } = string.Empty;
    public string FileHash { get; set; } = string.Empty;
    public string ContentHash { get; set; } = string.Empty;
    public DateTimeOffset StartedAtUtc { get; set; }
    public DateTimeOffset LastHeartbeatUtc { get; set; }
    public DateTimeOffset? EndedAtUtc { get; set; }
    public long ActiveSeconds { get; set; }
    public string EndReason { get; set; } = "Closed";
}

public static class SyncContractMapper
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        WriteIndented = false
    };

    public static string ToDirectionString(ReadingDirection dir) =>
        dir == ReadingDirection.LeftToRight ? "LTR" : "RTL";

    public static ReadingDirection ParseDirection(string? value) =>
        string.Equals(value, "LTR", StringComparison.OrdinalIgnoreCase)
            ? ReadingDirection.LeftToRight
            : ReadingDirection.RightToLeft;

    public static string ToFormatString(DocumentFormat format) => format switch
    {
        DocumentFormat.Cbz => "CBZ",
        DocumentFormat.Cbr => "CBR",
        DocumentFormat.Pdf => "PDF",
        _ => "UNKNOWN"
    };

    public static DocumentFormat ParseFormat(string? value) => value?.ToUpperInvariant() switch
    {
        "CBZ" => DocumentFormat.Cbz,
        "CBR" => DocumentFormat.Cbr,
        "PDF" => DocumentFormat.Pdf,
        _ => DocumentFormat.Unknown
    };

    public static SyncPayloadV1 Merge(
        SyncPayloadV1 local,
        SyncPayloadV1 remote,
        string localDeviceId,
        ConflictResolutionStrategy progressStrategy = ConflictResolutionStrategy.LastWriteWins)
    {
        return new SyncPayloadV1
        {
            SchemaVersion = 1,
            DeviceId = localDeviceId,
            GeneratedAtUtc = DateTimeOffset.UtcNow,
            Collections = MergeById(local.Collections, remote.Collections, c => c.Id, c => c.UpdatedAtUtc),
            Series = MergeById(local.Series, remote.Series, s => s.Id, s => s.UpdatedAtUtc),
            Volumes = MergeVolumes(local.Volumes, remote.Volumes),
            Progress = MergeProgress(local.Progress, remote.Progress, progressStrategy),
            Sessions = MergeSessions(local.Sessions, remote.Sessions),
            StarredPages = MergeStarredPages(local.StarredPages, remote.StarredPages)
        };
    }

    private static List<SyncStarredPageDto> MergeStarredPages(
        IEnumerable<SyncStarredPageDto> local,
        IEnumerable<SyncStarredPageDto> remote)
    {
        static string Key(SyncStarredPageDto sp)
        {
            string volKey = !string.IsNullOrWhiteSpace(sp.ContentHash)
                ? $"c:{sp.ContentHash.ToLowerInvariant()}"
                : (!string.IsNullOrWhiteSpace(sp.FileHash) ? $"f:{sp.FileHash.ToLowerInvariant()}" : $"id:{sp.VolumeId.ToLowerInvariant()}");
            return $"{volKey}#p{sp.PageIndex}";
        }

        return MergeById(local, remote, Key, sp => sp.UpdatedAtUtc);
    }

    private static List<T> MergeById<T>(
        IEnumerable<T> local,
        IEnumerable<T> remote,
        Func<T, string> keySelector,
        Func<T, DateTimeOffset> updatedSelector)
    {
        var map = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in local)
            map[keySelector(item).ToLowerInvariant()] = item;

        foreach (var item in remote)
        {
            string key = keySelector(item).ToLowerInvariant();
            if (!map.TryGetValue(key, out var existing) || updatedSelector(item) > updatedSelector(existing))
                map[key] = item;
        }
        return [.. map.Values];
    }

    private static List<SyncVolumeDto> MergeVolumes(IEnumerable<SyncVolumeDto> local, IEnumerable<SyncVolumeDto> remote)
    {
        static string Key(SyncVolumeDto v) =>
            !string.IsNullOrWhiteSpace(v.ContentHash)
                ? $"c:{v.ContentHash.ToLowerInvariant()}"
                : (!string.IsNullOrWhiteSpace(v.FileHash) ? $"f:{v.FileHash.ToLowerInvariant()}" : $"id:{v.Id.ToLowerInvariant()}");

        var map = new Dictionary<string, SyncVolumeDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in local) map[Key(v)] = v;
        foreach (var v in remote)
        {
            string key = Key(v);
            if (!map.TryGetValue(key, out var existing) || v.UpdatedAtUtc > existing.UpdatedAtUtc)
                map[key] = v;
        }
        return [.. map.Values];
    }

    private static List<SyncReadingProgressDto> MergeProgress(
        IEnumerable<SyncReadingProgressDto> local,
        IEnumerable<SyncReadingProgressDto> remote,
        ConflictResolutionStrategy strategy)
    {
        static string Key(SyncReadingProgressDto p) =>
            !string.IsNullOrWhiteSpace(p.ContentHash)
                ? $"c:{p.ContentHash.ToLowerInvariant()}"
                : (!string.IsNullOrWhiteSpace(p.FileHash) ? $"f:{p.FileHash.ToLowerInvariant()}" : $"id:{p.VolumeId.ToLowerInvariant()}");

        var map = new Dictionary<string, SyncReadingProgressDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in local) map[Key(p)] = p;
        foreach (var p in remote)
        {
            string key = Key(p);
            if (!map.TryGetValue(key, out var existing))
            {
                map[key] = p;
                continue;
            }

            bool takeRemote = strategy == ConflictResolutionStrategy.HighestPageWins
                ? p.HighestPageReached > existing.HighestPageReached ||
                  (p.HighestPageReached == existing.HighestPageReached && p.UpdatedAtUtc > existing.UpdatedAtUtc)
                : p.UpdatedAtUtc > existing.UpdatedAtUtc;

            if (takeRemote)
                map[key] = p;
        }
        return [.. map.Values];
    }

    private static List<SyncReadingSessionDto> MergeSessions(
        IEnumerable<SyncReadingSessionDto> local,
        IEnumerable<SyncReadingSessionDto> remote)
    {
        var map = new Dictionary<string, SyncReadingSessionDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in local) map[s.Id.ToLowerInvariant()] = s;
        foreach (var s in remote)
        {
            string key = s.Id.ToLowerInvariant();
            if (!map.TryGetValue(key, out var existing) || s.ActiveSeconds > existing.ActiveSeconds)
                map[key] = s;
        }
        return [.. map.Values];
    }
}

public sealed class GoogleDriveAppDataSyncService : ISyncProvider
{
    public const string DriveAppDataScope = "https://www.googleapis.com/auth/drive.appdata";
    private const string SyncFileName = "mangareader_sync_v1.json";

    private readonly HttpClient _http;
    private readonly Func<CancellationToken, Task<string?>> _getValidAccessTokenAsync;

    public string ProviderName => "Google Drive appDataFolder";

    public GoogleDriveAppDataSyncService(
        HttpClient http,
        Func<CancellationToken, Task<string?>> getValidAccessTokenAsync)
    {
        _http = http;
        _getValidAccessTokenAsync = getValidAccessTokenAsync;
    }

    public async Task<bool> IsConfiguredAsync(CancellationToken cancellationToken = default)
    {
        string? token = await _getValidAccessTokenAsync(cancellationToken).ConfigureAwait(false);
        return !string.IsNullOrWhiteSpace(token);
    }

    /// <summary>Descarga el snapshot remoto, lo fusiona con el local y sube el resultado a appDataFolder.</summary>
    public async Task<SyncPayloadV1> SyncAsync(
        SyncPayloadV1 localSnapshot,
        ConflictResolutionStrategy progressStrategy = ConflictResolutionStrategy.LastWriteWins,
        CancellationToken cancellationToken = default)
    {
        string accessToken = await _getValidAccessTokenAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("No hay un access_token de Google válido para sincronizar.");

        string? fileId = await FindSyncFileIdAsync(accessToken, cancellationToken).ConfigureAwait(false);
        SyncPayloadV1 merged = localSnapshot;

        if (fileId is not null)
        {
            var remote = await DownloadSnapshotAsync(accessToken, fileId, cancellationToken).ConfigureAwait(false);
            if (remote is not null)
            {
                merged = SyncContractMapper.Merge(localSnapshot, remote, localSnapshot.DeviceId, progressStrategy);
            }
        }

        string json = JsonSerializer.Serialize(merged, SyncContractMapper.JsonOptions);
        if (fileId is null)
            await CreateSyncFileAsync(accessToken, json, cancellationToken).ConfigureAwait(false);
        else
            await UpdateSyncFileAsync(accessToken, fileId, json, cancellationToken).ConfigureAwait(false);

        return merged;
    }

    /// <summary>Helper para refrescar access_token en OAuthPkceProvider.</summary>
    public static async Task<(string AccessToken, int ExpiresInSeconds)> RefreshAccessTokenAsync(
        HttpClient http,
        string tokenEndpoint,
        string clientId,
        string? clientSecret,
        string refreshToken,
        CancellationToken cancellationToken = default)
    {
        var form = new Dictionary<string, string>
        {
            ["client_id"] = clientId.Trim(),
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken
        };
        if (!string.IsNullOrWhiteSpace(clientSecret))
            form["client_secret"] = clientSecret.Trim();

        using var response = await http.PostAsync(tokenEndpoint, new FormUrlEncodedContent(form), cancellationToken)
            .ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        string accessToken = root.GetProperty("access_token").GetString()
            ?? throw new InvalidOperationException("Respuesta sin access_token.");
        int expiresIn = root.TryGetProperty("expires_in", out var ex) && ex.TryGetInt32(out int s) ? s : 3600;
        return (accessToken, expiresIn);
    }

    private async Task<string?> FindSyncFileIdAsync(string accessToken, CancellationToken ct)
    {
        string url = $"https://www.googleapis.com/drive/v3/files?spaces=appDataFolder&fields=files(id,name)&q={Uri.EscapeDataString($"name='{SyncFileName}' and trashed=false")}";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
        res.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        if (doc.RootElement.TryGetProperty("files", out var files) && files.GetArrayLength() > 0)
            return files[0].GetProperty("id").GetString();

        return null;
    }

    private async Task<SyncPayloadV1?> DownloadSnapshotAsync(string accessToken, string fileId, CancellationToken ct)
    {
        string url = $"https://www.googleapis.com/drive/v3/files/{fileId}?alt=media";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
        res.EnsureSuccessStatusCode();

        string json = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(json)
            ? null
            : JsonSerializer.Deserialize<SyncPayloadV1>(json, SyncContractMapper.JsonOptions);
    }

    private async Task CreateSyncFileAsync(string accessToken, string json, CancellationToken ct)
    {
        const string url = "https://www.googleapis.com/upload/drive/v3/files?uploadType=multipart";
        using var multipart = new MultipartContent("related");

        var metadata = JsonSerializer.Serialize(new
        {
            name = SyncFileName,
            parents = new[] { "appDataFolder" }
        });
        multipart.Add(new StringContent(metadata, Encoding.UTF8, "application/json"));
        multipart.Add(new StringContent(json, Encoding.UTF8, "application/json"));

        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = multipart };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
        res.EnsureSuccessStatusCode();
    }

    private async Task UpdateSyncFileAsync(string accessToken, string fileId, string json, CancellationToken ct)
    {
        string url = $"https://www.googleapis.com/upload/drive/v3/files/{fileId}?uploadType=media";
        using var req = new HttpRequestMessage(HttpMethod.Patch, url)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        using var res = await _http.SendAsync(req, ct).ConfigureAwait(false);
        res.EnsureSuccessStatusCode();
    }
}