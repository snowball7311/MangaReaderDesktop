using System.Globalization;
using System.Net.Http.Headers;
using System.Net.NetworkInformation;
using System.Text.Json;
using MangaReader.Auth.Configuration;
using MangaReader.Auth.Sync;
using MangaReader.Core.Abstractions;
using MangaReader.Core.Enums;
using MangaReader.Core.Sync;
using MangaReader.Data.Database;
using Microsoft.Data.Sqlite;

namespace MangaReader.App.Services;

public sealed class GoogleDriveSyncCoordinator
{
    private const AuthProviderType GoogleProvider = (AuthProviderType)2;
    private static readonly HttpClient Http = new();

    private readonly LocalAppPaths _paths;
    private readonly ProfileContext _profileContext;
    private readonly IProfileRegistryRepository _profileRegistry;
    private readonly ITokenStore _tokenStore;
    private readonly ProfileConnectionAccessor _connectionAccessor;
    private readonly SemaphoreSlim _syncLock = new(1, 1);
    private readonly string _pendingFlagPath;
    private CancellationTokenSource? _syncLoopCts;

    public bool IsSyncing { get; private set; }
    public bool HasPendingSync { get; private set; }
    public DateTimeOffset? LastSyncUtc { get; private set; }
    public string? LastStatusMessage { get; private set; }

    public event Action? SyncStateChanged;

    public GoogleDriveSyncCoordinator(
        LocalAppPaths paths,
        ProfileContext profileContext,
        IProfileRegistryRepository profileRegistry,
        ITokenStore tokenStore,
        ProfileConnectionAccessor connectionAccessor)
    {
        _paths = paths;
        _profileContext = profileContext;
        _profileRegistry = profileRegistry;
        _tokenStore = tokenStore;
        _connectionAccessor = connectionAccessor;
        _pendingFlagPath = Path.Combine(paths.AppDataRoot, "sync_pending.flag");
        HasPendingSync = File.Exists(_pendingFlagPath);
    }

    public void MarkPendingSync()
    {
        HasPendingSync = true;
        try { File.WriteAllText(_pendingFlagPath, DateTimeOffset.UtcNow.ToString("O")); } catch { }
        SyncStateChanged?.Invoke();
    }

    private void ClearPendingSync()
    {
        HasPendingSync = false;
        try { if (File.Exists(_pendingFlagPath)) File.Delete(_pendingFlagPath); } catch { }
    }

    public void StartForegroundSyncLoop()
    {
        if (_syncLoopCts is not null) return;
        _syncLoopCts = new CancellationTokenSource();
        var token = _syncLoopCts.Token;

        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(20));
            try
            {
                while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
                {
                    if (_profileContext.ActiveProfile.Provider != GoogleProvider) continue;
                    if (!HasPendingSync || IsSyncing) continue;
                    if (!NetworkInterface.GetIsNetworkAvailable())
                    {
                        LastStatusMessage = "Sin conexión: cambios guardados localmente en cola.";
                        SyncStateChanged?.Invoke();
                        continue;
                    }
                    await SyncNowAsync(token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, token);
    }

    public void StopForegroundSyncLoop()
    {
        if (_syncLoopCts is null) return;
        try { _syncLoopCts.Cancel(); _syncLoopCts.Dispose(); } catch { }
        _syncLoopCts = null;
    }

    public async Task<(bool Succeeded, string Message)> SyncNowAsync(CancellationToken cancellationToken = default)
    {
        var profile = _profileContext.ActiveProfile;
        if (profile.Provider != GoogleProvider)
        {
            return (false, "Iniciá sesión con Google para sincronizar.");
        }

        if (!NetworkInterface.GetIsNetworkAvailable())
        {
            MarkPendingSync();
            LastStatusMessage = "Sin conexión: cambios guardados localmente para sincronizar luego.";
            SyncStateChanged?.Invoke();
            return (false, LastStatusMessage);
        }

        if (!await _syncLock.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return (false, "Ya hay una sincronización en curso.");
        }

        IsSyncing = true;
        SyncStateChanged?.Invoke();
        try
        {
            await EnsureGoogleAvatarCachedAsync(cancellationToken).ConfigureAwait(false);

            string deviceId = GetOrCreateDeviceId();
            var driveService = new GoogleDriveAppDataSyncService(
                Http,
                ct => GetValidGoogleAccessTokenAsync(profile.Id, ct));

            var localSnapshot = await BuildSnapshotAsync(deviceId, cancellationToken).ConfigureAwait(false);
            var merged = await driveService.SyncAsync(
                localSnapshot,
                ConflictResolutionStrategy.LastWriteWins,
                cancellationToken).ConfigureAwait(false);

            await ApplyMergedSnapshotAsync(merged, cancellationToken).ConfigureAwait(false);

            LastSyncUtc = DateTimeOffset.UtcNow;
            ClearPendingSync();
            LastStatusMessage = "Sincronizado con Google Drive.";
            return (true, LastStatusMessage);
        }
        catch (Exception ex)
        {
            MarkPendingSync();
            LastStatusMessage = $"Sin conexión o error al sincronizar: {ex.Message}";
            return (false, LastStatusMessage);
        }
        finally
        {
            IsSyncing = false;
            _syncLock.Release();
            SyncStateChanged?.Invoke();
        }
    }

    public async Task EnsureGoogleAvatarCachedAsync(CancellationToken ct = default)
    {
        var profile = _profileContext.ActiveProfile;
        if (profile.Provider != GoogleProvider) return;

        if (!string.IsNullOrWhiteSpace(profile.AvatarPath) && File.Exists(profile.AvatarPath))
            return;

        string? token = await GetValidGoogleAccessTokenAsync(profile.Id, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(token)) return;

        using var req = new HttpRequestMessage(HttpMethod.Get, "https://openidconnect.googleapis.com/v1/userinfo");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var res = await Http.SendAsync(req, ct).ConfigureAwait(false);
        if (!res.IsSuccessStatusCode) return;

        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        if (!doc.RootElement.TryGetProperty("picture", out var picEl)) return;
        string? pictureUrl = picEl.GetString();
        if (string.IsNullOrWhiteSpace(pictureUrl)) return;

        byte[] bytes = await Http.GetByteArrayAsync(pictureUrl, ct).ConfigureAwait(false);
        if (bytes.Length == 0) return;

        string folder = Path.Combine(_paths.ProfilesRootDirectory, profile.StorageFolderName);
        Directory.CreateDirectory(folder);
        string targetPath = Path.Combine(folder, "google_avatar.jpg");
        await File.WriteAllBytesAsync(targetPath, bytes, ct).ConfigureAwait(false);

        profile.AvatarPath = targetPath;
        profile.LastUsedAtUtc = DateTimeOffset.UtcNow;
        await _profileRegistry.UpsertProfileAsync(profile, ct).ConfigureAwait(false);
        _profileContext.NotifyProfileUpdated(profile);
    }

    private async Task<string?> GetValidGoogleAccessTokenAsync(Guid profileId, CancellationToken ct)
    {
        var tokens = await _tokenStore.LoadAsync(profileId, ct).ConfigureAwait(false);
        if (tokens is null) return null;

        if (!string.IsNullOrWhiteSpace(tokens.AccessToken) &&
            tokens.ExpiresAtUtc is { } exp &&
            exp > DateTimeOffset.UtcNow.AddMinutes(1))
        {
            return tokens.AccessToken;
        }

        if (string.IsNullOrWhiteSpace(tokens.RefreshToken))
        {
            return null;
        }

        var config = AuthConfigLoader.Load(_paths.AuthConfigPath).Google;
        if (string.IsNullOrWhiteSpace(config.ClientId) || string.IsNullOrWhiteSpace(config.TokenEndpoint))
        {
            return null;
        }

        var (newAccessToken, expiresIn) = await GoogleDriveAppDataSyncService.RefreshAccessTokenAsync(
            Http,
            config.TokenEndpoint,
            config.ClientId,
            config.ClientSecret,
            tokens.RefreshToken,
            ct).ConfigureAwait(false);

        tokens.AccessToken = newAccessToken;
        tokens.ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(Math.Max(60, expiresIn - 60));
        await _tokenStore.SaveAsync(profileId, tokens, ct).ConfigureAwait(false);
        return newAccessToken;
    }

    private string GetOrCreateDeviceId()
    {
        string path = Path.Combine(_paths.AppDataRoot, "device.id");
        if (File.Exists(path))
        {
            string existing = File.ReadAllText(path).Trim();
            if (!string.IsNullOrWhiteSpace(existing)) return existing;
        }
        string created = Guid.NewGuid().ToString("D").ToLowerInvariant();
        File.WriteAllText(path, created);
        return created;
    }

    private async Task<SyncPayloadV1> BuildSnapshotAsync(string deviceId, CancellationToken ct)
    {
        var payload = new SyncPayloadV1
        {
            SchemaVersion = 1,
            DeviceId = deviceId,
            GeneratedAtUtc = DateTimeOffset.UtcNow
        };

        await using var conn = await _connectionAccessor.CurrentFactory.OpenConnectionAsync(ct).ConfigureAwait(false);

        // Collections
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT Id, Name, Description, ParentCollectionId, CreatedAtUtc, UpdatedAtUtc, DeletedAtUtc, LastModifiedByDeviceId, SyncVersion FROM Collections";
            await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await r.ReadAsync(ct).ConfigureAwait(false))
            {
                payload.Collections.Add(new SyncCollectionDto
                {
                    Id = r.GetString(0).ToLowerInvariant(),
                    Name = r.GetString(1),
                    Description = r.IsDBNull(2) ? null : r.GetString(2),
                    ParentCollectionId = r.IsDBNull(3) ? null : r.GetString(3).ToLowerInvariant(),
                    CreatedAtUtc = ParseDate(r.GetString(4)),
                    UpdatedAtUtc = ParseDate(r.GetString(5)),
                    DeletedAtUtc = r.IsDBNull(6) ? null : ParseDate(r.GetString(6)),
                    LastModifiedByDeviceId = r.GetString(7),
                    SyncVersion = r.GetInt64(8)
                });
            }
        }

        // Series
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT Id, Title, CollectionId, DefaultDirection, CreatedAtUtc, UpdatedAtUtc, DeletedAtUtc, LastModifiedByDeviceId, SyncVersion FROM Series";
            await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await r.ReadAsync(ct).ConfigureAwait(false))
            {
                payload.Series.Add(new SyncSeriesDto
                {
                    Id = r.GetString(0).ToLowerInvariant(),
                    Title = r.GetString(1),
                    CollectionId = r.IsDBNull(2) ? null : r.GetString(2).ToLowerInvariant(),
                    DefaultDirection = SyncContractMapper.ToDirectionString((ReadingDirection)r.GetInt32(3)),
                    CreatedAtUtc = ParseDate(r.GetString(4)),
                    UpdatedAtUtc = ParseDate(r.GetString(5)),
                    DeletedAtUtc = r.IsDBNull(6) ? null : ParseDate(r.GetString(6)),
                    LastModifiedByDeviceId = r.GetString(7),
                    SyncVersion = r.GetInt64(8)
                });
            }
        }

        // Volumes
        var hashByVolumeId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var contentHashByVolumeId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT Id, SeriesId, Title, DisplayOrder, VolumeLabel, FileHash, Format, PageCount, NeedsOrderReview, IsMissing, UpdatedAtUtc, DeletedAtUtc, LastModifiedByDeviceId, SyncVersion, ContentHash, PerceptualHashesJson FROM Volumes";
            await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await r.ReadAsync(ct).ConfigureAwait(false))
            {
                string id = r.GetString(0).ToLowerInvariant();
                string fileHash = (r.IsDBNull(5) ? string.Empty : r.GetString(5)).ToLowerInvariant();
                string contentHash = (r.IsDBNull(14) ? string.Empty : r.GetString(14)).ToLowerInvariant();
                string? pHashesJson = r.IsDBNull(15) ? null : r.GetString(15);
                List<string>? pHashes = null;
                if (!string.IsNullOrWhiteSpace(pHashesJson))
                {
                    try { pHashes = JsonSerializer.Deserialize<List<string>>(pHashesJson); } catch { }
                }

                hashByVolumeId[id] = fileHash;
                contentHashByVolumeId[id] = contentHash;

                payload.Volumes.Add(new SyncVolumeDto
                {
                    Id = id,
                    SeriesId = r.GetString(1).ToLowerInvariant(),
                    Title = r.GetString(2),
                    DisplayOrder = r.GetDouble(3),
                    VolumeLabel = r.IsDBNull(4) ? null : r.GetString(4),
                    FileHash = fileHash,
                    ContentHash = contentHash,
                    PerceptualHashes = pHashes,
                    Format = SyncContractMapper.ToFormatString((DocumentFormat)r.GetInt32(6)),
                    PageCount = r.GetInt32(7),
                    NeedsOrderReview = r.GetInt64(8) != 0,
                    IsMissing = r.GetInt64(9) != 0,
                    UpdatedAtUtc = ParseDate(r.GetString(10)),
                    DeletedAtUtc = r.IsDBNull(11) ? null : ParseDate(r.GetString(11)),
                    LastModifiedByDeviceId = r.GetString(12),
                    SyncVersion = r.GetInt64(13)
                });
            }
        }

        // Progress
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT Id, VolumeId, LastPageIndex, HighestPageReached, TotalPages, CompletionPercent, IsStarted, FirstValidReadAtUtc, LastReadAtUtc, UpdatedAtUtc, DeletedAtUtc, LastModifiedByDeviceId, SyncVersion FROM ReadingProgress";
            await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await r.ReadAsync(ct).ConfigureAwait(false))
            {
                string volId = r.GetString(1).ToLowerInvariant();
                hashByVolumeId.TryGetValue(volId, out string? fileHash);
                contentHashByVolumeId.TryGetValue(volId, out string? contentHash);
                payload.Progress.Add(new SyncReadingProgressDto
                {
                    Id = r.GetString(0).ToLowerInvariant(),
                    VolumeId = volId,
                    FileHash = fileHash ?? string.Empty,
                    ContentHash = contentHash ?? string.Empty,
                    LastPageIndex = r.GetInt32(2),
                    HighestPageReached = r.GetInt32(3),
                    TotalPages = r.GetInt32(4),
                    CompletionPercent = r.GetDouble(5),
                    IsStarted = r.GetInt64(6) != 0,
                    FirstValidReadAtUtc = r.IsDBNull(7) ? null : ParseDate(r.GetString(7)),
                    LastReadAtUtc = r.IsDBNull(8) ? null : ParseDate(r.GetString(8)),
                    UpdatedAtUtc = ParseDate(r.GetString(9)),
                    DeletedAtUtc = r.IsDBNull(10) ? null : ParseDate(r.GetString(10)),
                    LastModifiedByDeviceId = r.GetString(11),
                    SyncVersion = r.GetInt64(12)
                });
            }
        }

        // Sessions
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT Id, VolumeId, StartedAtUtc, LastHeartbeatUtc, EndedAtUtc, ActiveSeconds, EndReason FROM ReadingSessions";
            await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await r.ReadAsync(ct).ConfigureAwait(false))
            {
                string volId = r.GetString(1).ToLowerInvariant();
                hashByVolumeId.TryGetValue(volId, out string? fileHash);
                contentHashByVolumeId.TryGetValue(volId, out string? contentHash);
                payload.Sessions.Add(new SyncReadingSessionDto
                {
                    Id = r.GetString(0).ToLowerInvariant(),
                    VolumeId = volId,
                    FileHash = fileHash ?? string.Empty,
                    ContentHash = contentHash ?? string.Empty,
                    StartedAtUtc = ParseDate(r.GetString(2)),
                    LastHeartbeatUtc = ParseDate(r.GetString(3)),
                    EndedAtUtc = r.IsDBNull(4) ? null : ParseDate(r.GetString(4)),
                    ActiveSeconds = r.GetInt64(5),
                    EndReason = ((ReadingSessionEndReason)r.GetInt32(6)).ToString()
                });
            }
        }

        var starredService = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<StarredPagesService>(App.Current.Services);
        payload.StarredPages = starredService.LoadAll();

        return payload;
    }

    private async Task ApplyMergedSnapshotAsync(SyncPayloadV1 merged, CancellationToken ct)
    {
        var starredService = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<StarredPagesService>(App.Current.Services);
        starredService.SaveAll(merged.StarredPages);

        await using var conn = await _connectionAccessor.CurrentFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);

        foreach (var c in merged.Collections)
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO Collections (Id, Name, Description, ParentCollectionId, CreatedAtUtc, UpdatedAtUtc, DeletedAtUtc, LastModifiedByDeviceId, SyncVersion)
                VALUES ($id, $name, $desc, $parent, $created, $updated, $deleted, $dev, $ver)
                ON CONFLICT(Id) DO UPDATE SET
                    Name = excluded.Name,
                    Description = excluded.Description,
                    ParentCollectionId = excluded.ParentCollectionId,
                    UpdatedAtUtc = excluded.UpdatedAtUtc,
                    DeletedAtUtc = excluded.DeletedAtUtc,
                    LastModifiedByDeviceId = excluded.LastModifiedByDeviceId,
                    SyncVersion = excluded.SyncVersion
                WHERE excluded.UpdatedAtUtc >= Collections.UpdatedAtUtc
                """;
            cmd.Parameters.AddWithValue("$id", c.Id.ToLowerInvariant());
            cmd.Parameters.AddWithValue("$name", c.Name);
            cmd.Parameters.AddWithValue("$desc", (object?)c.Description ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$parent", (object?)c.ParentCollectionId?.ToLowerInvariant() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$created", FormatDate(c.CreatedAtUtc));
            cmd.Parameters.AddWithValue("$updated", FormatDate(c.UpdatedAtUtc));
            cmd.Parameters.AddWithValue("$deleted", c.DeletedAtUtc.HasValue ? FormatDate(c.DeletedAtUtc.Value) : DBNull.Value);
            cmd.Parameters.AddWithValue("$dev", c.LastModifiedByDeviceId);
            cmd.Parameters.AddWithValue("$ver", c.SyncVersion);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        foreach (var s in merged.Series)
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO Series (Id, Title, CollectionId, DefaultDirection, CreatedAtUtc, UpdatedAtUtc, DeletedAtUtc, LastModifiedByDeviceId, SyncVersion)
                VALUES ($id, $title, $col, $dir, $created, $updated, $deleted, $dev, $ver)
                ON CONFLICT(Id) DO UPDATE SET
                    Title = excluded.Title,
                    CollectionId = excluded.CollectionId,
                    DefaultDirection = excluded.DefaultDirection,
                    UpdatedAtUtc = excluded.UpdatedAtUtc,
                    DeletedAtUtc = excluded.DeletedAtUtc,
                    LastModifiedByDeviceId = excluded.LastModifiedByDeviceId,
                    SyncVersion = excluded.SyncVersion
                WHERE excluded.UpdatedAtUtc >= Series.UpdatedAtUtc
                """;
            cmd.Parameters.AddWithValue("$id", s.Id.ToLowerInvariant());
            cmd.Parameters.AddWithValue("$title", s.Title);
            cmd.Parameters.AddWithValue("$col", (object?)s.CollectionId?.ToLowerInvariant() ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$dir", (int)SyncContractMapper.ParseDirection(s.DefaultDirection));
            cmd.Parameters.AddWithValue("$created", FormatDate(s.CreatedAtUtc));
            cmd.Parameters.AddWithValue("$updated", FormatDate(s.UpdatedAtUtc));
            cmd.Parameters.AddWithValue("$deleted", s.DeletedAtUtc.HasValue ? FormatDate(s.DeletedAtUtc.Value) : DBNull.Value);
            cmd.Parameters.AddWithValue("$dev", s.LastModifiedByDeviceId);
            cmd.Parameters.AddWithValue("$ver", s.SyncVersion);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        var volIdByContentHash = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var volIdByHash = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var volIdByRemoteId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT Id, FileHash, ContentHash FROM Volumes";
            await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await r.ReadAsync(ct).ConfigureAwait(false))
            {
                string id = r.GetString(0);
                string h = (r.IsDBNull(1) ? string.Empty : r.GetString(1)).ToLowerInvariant();
                string ch = (r.IsDBNull(2) ? string.Empty : r.GetString(2)).ToLowerInvariant();
                volIdByRemoteId[id.ToLowerInvariant()] = id;
                if (!string.IsNullOrEmpty(h)) volIdByHash[h] = id;
                if (!string.IsNullOrEmpty(ch)) volIdByContentHash[ch] = id;
            }
        }

        foreach (var v in merged.Volumes)
        {
            string h = v.FileHash.ToLowerInvariant();
            string ch = (v.ContentHash ?? string.Empty).ToLowerInvariant();
            string? pHashesJson = v.PerceptualHashes is { Count: > 0 }
                ? JsonSerializer.Serialize(v.PerceptualHashes)
                : null;

            string? existingId = (!string.IsNullOrEmpty(ch) && volIdByContentHash.TryGetValue(ch, out var byCh))
                ? byCh
                : ((!string.IsNullOrEmpty(h) && volIdByHash.TryGetValue(h, out var byH))
                    ? byH
                    : (volIdByRemoteId.TryGetValue(v.Id.ToLowerInvariant(), out var byId) ? byId : null));

            if (existingId is not null)
            {
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    UPDATE Volumes SET
                        Title = CASE WHEN UpdatedAtUtc <= $updated THEN $title ELSE Title END,
                        DisplayOrder = CASE WHEN UpdatedAtUtc <= $updated THEN $ord ELSE DisplayOrder END,
                        VolumeLabel = CASE WHEN UpdatedAtUtc <= $updated THEN $lbl ELSE VolumeLabel END,
                        ContentHash = CASE WHEN $contentHash != '' AND ContentHash = '' THEN $contentHash ELSE ContentHash END,
                        PerceptualHashesJson = COALESCE(PerceptualHashesJson, $pHashes),
                        Format = CASE WHEN UpdatedAtUtc <= $updated THEN $fmt ELSE Format END,
                        PageCount = CASE WHEN $pc > 0 AND PageCount = 0 THEN $pc WHEN UpdatedAtUtc <= $updated THEN $pc ELSE PageCount END,
                        NeedsOrderReview = CASE WHEN UpdatedAtUtc <= $updated THEN $rev ELSE NeedsOrderReview END,
                        UpdatedAtUtc = CASE WHEN UpdatedAtUtc <= $updated THEN $updated ELSE UpdatedAtUtc END,
                        DeletedAtUtc = CASE WHEN UpdatedAtUtc <= $updated THEN $deleted ELSE DeletedAtUtc END,
                        LastModifiedByDeviceId = CASE WHEN UpdatedAtUtc <= $updated THEN $dev ELSE LastModifiedByDeviceId END,
                        SyncVersion = CASE WHEN UpdatedAtUtc <= $updated THEN $ver ELSE SyncVersion END
                    WHERE Id = $id
                    """;
                cmd.Parameters.AddWithValue("$id", existingId);
                cmd.Parameters.AddWithValue("$title", v.Title);
                cmd.Parameters.AddWithValue("$ord", v.DisplayOrder);
                cmd.Parameters.AddWithValue("$lbl", v.VolumeLabel ?? string.Empty);
                cmd.Parameters.AddWithValue("$contentHash", ch);
                cmd.Parameters.AddWithValue("$pHashes", (object?)pHashesJson ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$fmt", (int)SyncContractMapper.ParseFormat(v.Format));
                cmd.Parameters.AddWithValue("$pc", v.PageCount);
                cmd.Parameters.AddWithValue("$rev", v.NeedsOrderReview ? 1 : 0);
                cmd.Parameters.AddWithValue("$updated", FormatDate(v.UpdatedAtUtc));
                cmd.Parameters.AddWithValue("$deleted", v.DeletedAtUtc.HasValue ? FormatDate(v.DeletedAtUtc.Value) : DBNull.Value);
                cmd.Parameters.AddWithValue("$dev", v.LastModifiedByDeviceId);
                cmd.Parameters.AddWithValue("$ver", v.SyncVersion);
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                volIdByRemoteId[v.Id.ToLowerInvariant()] = existingId;
                if (!string.IsNullOrEmpty(h)) volIdByHash[h] = existingId;
                if (!string.IsNullOrEmpty(ch)) volIdByContentHash[ch] = existingId;
            }
            else
            {
                string newId = v.Id.ToLowerInvariant();
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO Volumes (Id, SeriesId, Title, DisplayOrder, VolumeLabel, FilePath, FileHash, ContentHash, PerceptualHashesJson, Format, PageCount, NeedsOrderReview, IsMissing, CreatedAtUtc, UpdatedAtUtc, DeletedAtUtc, LastModifiedByDeviceId, SyncVersion)
                    VALUES ($id, $sid, $title, $ord, $lbl, '', $hash, $contentHash, $pHashes, $fmt, $pc, $rev, 1, $updated, $updated, $deleted, $dev, $ver)
                    """;
                cmd.Parameters.AddWithValue("$id", newId);
                cmd.Parameters.AddWithValue("$sid", v.SeriesId.ToLowerInvariant());
                cmd.Parameters.AddWithValue("$title", v.Title);
                cmd.Parameters.AddWithValue("$ord", v.DisplayOrder);
                cmd.Parameters.AddWithValue("$lbl", v.VolumeLabel ?? string.Empty);
                cmd.Parameters.AddWithValue("$hash", h);
                cmd.Parameters.AddWithValue("$contentHash", ch);
                cmd.Parameters.AddWithValue("$pHashes", (object?)pHashesJson ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$fmt", (int)SyncContractMapper.ParseFormat(v.Format));
                cmd.Parameters.AddWithValue("$pc", v.PageCount);
                cmd.Parameters.AddWithValue("$rev", v.NeedsOrderReview ? 1 : 0);
                cmd.Parameters.AddWithValue("$updated", FormatDate(v.UpdatedAtUtc));
                cmd.Parameters.AddWithValue("$deleted", v.DeletedAtUtc.HasValue ? FormatDate(v.DeletedAtUtc.Value) : DBNull.Value);
                cmd.Parameters.AddWithValue("$dev", v.LastModifiedByDeviceId);
                cmd.Parameters.AddWithValue("$ver", v.SyncVersion);
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                volIdByRemoteId[v.Id.ToLowerInvariant()] = newId;
                if (!string.IsNullOrEmpty(h)) volIdByHash[h] = newId;
                if (!string.IsNullOrEmpty(ch)) volIdByContentHash[ch] = newId;
            }
        }

        foreach (var p in merged.Progress)
        {
            string h = p.FileHash.ToLowerInvariant();
            string ch = (p.ContentHash ?? string.Empty).ToLowerInvariant();
            string? localVolId = (!string.IsNullOrEmpty(ch) && volIdByContentHash.TryGetValue(ch, out var byCh))
                ? byCh
                : ((!string.IsNullOrEmpty(h) && volIdByHash.TryGetValue(h, out var byH))
                    ? byH
                    : (volIdByRemoteId.TryGetValue(p.VolumeId.ToLowerInvariant(), out var byId) ? byId : null));
            if (localVolId is null) continue;

            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO ReadingProgress (Id, VolumeId, LastPageIndex, HighestPageReached, TotalPages, CompletionPercent, IsStarted, FirstValidReadAtUtc, LastReadAtUtc, UpdatedAtUtc, DeletedAtUtc, LastModifiedByDeviceId, SyncVersion)
                VALUES ($id, $vid, $last, $high, $tot, $pct, $started, $first, $lastRead, $updated, $deleted, $dev, $ver)
                ON CONFLICT(VolumeId) DO UPDATE SET
                    LastPageIndex = excluded.LastPageIndex,
                    HighestPageReached = MAX(ReadingProgress.HighestPageReached, excluded.HighestPageReached),
                    TotalPages = CASE WHEN excluded.TotalPages > 0 THEN excluded.TotalPages ELSE ReadingProgress.TotalPages END,
                    CompletionPercent = excluded.CompletionPercent,
                    IsStarted = CASE WHEN excluded.IsStarted = 1 OR ReadingProgress.IsStarted = 1 THEN 1 ELSE 0 END,
                    FirstValidReadAtUtc = COALESCE(ReadingProgress.FirstValidReadAtUtc, excluded.FirstValidReadAtUtc),
                    LastReadAtUtc = excluded.LastReadAtUtc,
                    UpdatedAtUtc = excluded.UpdatedAtUtc,
                    DeletedAtUtc = excluded.DeletedAtUtc,
                    LastModifiedByDeviceId = excluded.LastModifiedByDeviceId,
                    SyncVersion = excluded.SyncVersion
                WHERE excluded.UpdatedAtUtc >= ReadingProgress.UpdatedAtUtc
                """;
            cmd.Parameters.AddWithValue("$id", p.Id.ToLowerInvariant());
            cmd.Parameters.AddWithValue("$vid", localVolId);
            cmd.Parameters.AddWithValue("$last", p.LastPageIndex);
            cmd.Parameters.AddWithValue("$high", p.HighestPageReached);
            cmd.Parameters.AddWithValue("$tot", p.TotalPages);
            cmd.Parameters.AddWithValue("$pct", p.CompletionPercent);
            cmd.Parameters.AddWithValue("$started", p.IsStarted ? 1 : 0);
            cmd.Parameters.AddWithValue("$first", p.FirstValidReadAtUtc.HasValue ? FormatDate(p.FirstValidReadAtUtc.Value) : DBNull.Value);
            cmd.Parameters.AddWithValue("$lastRead", p.LastReadAtUtc.HasValue ? FormatDate(p.LastReadAtUtc.Value) : DBNull.Value);
            cmd.Parameters.AddWithValue("$updated", FormatDate(p.UpdatedAtUtc));
            cmd.Parameters.AddWithValue("$deleted", p.DeletedAtUtc.HasValue ? FormatDate(p.DeletedAtUtc.Value) : DBNull.Value);
            cmd.Parameters.AddWithValue("$dev", p.LastModifiedByDeviceId);
            cmd.Parameters.AddWithValue("$ver", p.SyncVersion);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        foreach (var sess in merged.Sessions)
        {
            string h = sess.FileHash.ToLowerInvariant();
            string ch = (sess.ContentHash ?? string.Empty).ToLowerInvariant();
            string? localVolId = (!string.IsNullOrEmpty(ch) && volIdByContentHash.TryGetValue(ch, out var byCh))
                ? byCh
                : ((!string.IsNullOrEmpty(h) && volIdByHash.TryGetValue(h, out var byH))
                    ? byH
                    : (volIdByRemoteId.TryGetValue(sess.VolumeId.ToLowerInvariant(), out var byId) ? byId : null));
            if (localVolId is null) continue;

            var reason = Enum.TryParse<ReadingSessionEndReason>(sess.EndReason, ignoreCase: true, out var parsed)
                ? parsed
                : ReadingSessionEndReason.Closed;

            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO ReadingSessions (Id, VolumeId, StartedAtUtc, LastHeartbeatUtc, EndedAtUtc, ActiveSeconds, EndReason)
                VALUES ($id, $vid, $start, $hb, $end, $sec, $reason)
                ON CONFLICT(Id) DO UPDATE SET
                    LastHeartbeatUtc = excluded.LastHeartbeatUtc,
                    EndedAtUtc = COALESCE(excluded.EndedAtUtc, ReadingSessions.EndedAtUtc),
                    ActiveSeconds = MAX(ReadingSessions.ActiveSeconds, excluded.ActiveSeconds),
                    EndReason = excluded.EndReason
                WHERE excluded.ActiveSeconds >= ReadingSessions.ActiveSeconds
                """;
            cmd.Parameters.AddWithValue("$id", sess.Id.ToLowerInvariant());
            cmd.Parameters.AddWithValue("$vid", localVolId);
            cmd.Parameters.AddWithValue("$start", FormatDate(sess.StartedAtUtc));
            cmd.Parameters.AddWithValue("$hb", FormatDate(sess.LastHeartbeatUtc));
            cmd.Parameters.AddWithValue("$end", sess.EndedAtUtc.HasValue ? FormatDate(sess.EndedAtUtc.Value) : DBNull.Value);
            cmd.Parameters.AddWithValue("$sec", sess.ActiveSeconds);
            cmd.Parameters.AddWithValue("$reason", (int)reason);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await tx.CommitAsync(ct).ConfigureAwait(false);
    }

    private static string FormatDate(DateTimeOffset dt) =>
        dt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseDate(string raw) =>
        DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dt)
            ? dt.ToUniversalTime()
            : DateTimeOffset.UtcNow;
}
