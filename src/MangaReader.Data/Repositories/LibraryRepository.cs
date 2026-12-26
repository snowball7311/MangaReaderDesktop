using MangaReader.Core.Abstractions;
using MangaReader.Core.Enums;
using MangaReader.Core.Models;
using MangaReader.Data.Database;
using Microsoft.Data.Sqlite;

namespace MangaReader.Data.Repositories;

public sealed class LibraryRepository : ILibraryRepository
{
    private readonly Func<SqliteConnectionFactory> _factoryProvider;

    public LibraryRepository(ProfileConnectionAccessor accessor)
    {
        _factoryProvider = () => accessor.CurrentFactory;
    }

    public LibraryRepository(SqliteConnectionFactory connectionFactory)
    {
        _factoryProvider = () => connectionFactory;
    }

    public async Task UpsertCollectionAsync(Collection collection, CancellationToken cancellationToken = default)
    {
        await using var conn = await _factoryProvider().OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Collections (Id, Name, Description, ParentCollectionId, CreatedAtUtc, UpdatedAtUtc, DeletedAtUtc, LastModifiedByDeviceId, SyncVersion)
            VALUES ($id, $name, $desc, $parentId, $created, $updated, $deleted, $deviceId, $syncVer)
            ON CONFLICT(Id) DO UPDATE SET
                Name = excluded.Name,
                Description = excluded.Description,
                ParentCollectionId = excluded.ParentCollectionId,
                UpdatedAtUtc = excluded.UpdatedAtUtc,
                DeletedAtUtc = excluded.DeletedAtUtc,
                LastModifiedByDeviceId = excluded.LastModifiedByDeviceId,
                SyncVersion = excluded.SyncVersion;
            """;
        cmd.Parameters.AddWithValue("$id", collection.Id.ToString());
        cmd.Parameters.AddWithValue("$name", collection.Name);
        cmd.Parameters.AddWithValue("$desc", (object?)collection.Description ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$parentId", collection.ParentCollectionId?.ToString() ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$created", collection.CreatedAtUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$updated", collection.UpdatedAtUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$deleted", collection.DeletedAtUtc?.ToString("O") ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$deviceId", collection.LastModifiedByDeviceId);
        cmd.Parameters.AddWithValue("$syncVer", collection.SyncVersion);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<Collection>> GetCollectionsAsync(CancellationToken cancellationToken = default)
    {
        var list = new List<Collection>();
        await using var conn = await _factoryProvider().OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, Name, Description, ParentCollectionId, CreatedAtUtc, UpdatedAtUtc, DeletedAtUtc, LastModifiedByDeviceId, SyncVersion
            FROM Collections
            WHERE DeletedAtUtc IS NULL
            ORDER BY Name COLLATE NOCASE ASC;
            """;

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new Collection
            {
                Id = Guid.Parse(reader.GetString(0)),
                Name = reader.GetString(1),
                Description = reader.IsDBNull(2) ? null : reader.GetString(2),
                ParentCollectionId = reader.IsDBNull(3) ? null : Guid.Parse(reader.GetString(3)),
                CreatedAtUtc = DateTimeOffset.Parse(reader.GetString(4)),
                UpdatedAtUtc = DateTimeOffset.Parse(reader.GetString(5)),
                DeletedAtUtc = reader.IsDBNull(6) ? null : DateTimeOffset.Parse(reader.GetString(6)),
                LastModifiedByDeviceId = reader.GetString(7),
                SyncVersion = reader.GetInt64(8)
            });
        }

        return list;
    }

    public async Task DeleteCollectionAsync(Guid collectionId, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow.ToString("O");
        await using var conn = await _factoryProvider().OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await using (var detach = conn.CreateCommand())
        {
            detach.Transaction = tx;
            detach.CommandText = "UPDATE Series SET CollectionId = NULL, UpdatedAtUtc = $now, SyncVersion = SyncVersion + 1 WHERE CollectionId = $id;";
            detach.Parameters.AddWithValue("$now", now);
            detach.Parameters.AddWithValue("$id", collectionId.ToString());
            await detach.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var del = conn.CreateCommand())
        {
            del.Transaction = tx;
            del.CommandText = "UPDATE Collections SET DeletedAtUtc = $now, UpdatedAtUtc = $now, SyncVersion = SyncVersion + 1 WHERE Id = $id;";
            del.Parameters.AddWithValue("$now", now);
            del.Parameters.AddWithValue("$id", collectionId.ToString());
            await del.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpsertSeriesAsync(Series series, CancellationToken cancellationToken = default)
    {
        await using var conn = await _factoryProvider().OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Series (Id, Title, CollectionId, DefaultDirection, CreatedAtUtc, UpdatedAtUtc, DeletedAtUtc, LastModifiedByDeviceId, SyncVersion)
            VALUES ($id, $title, $collectionId, $dir, $created, $updated, $deleted, $deviceId, $syncVer)
            ON CONFLICT(Id) DO UPDATE SET
                Title = excluded.Title,
                CollectionId = excluded.CollectionId,
                DefaultDirection = excluded.DefaultDirection,
                UpdatedAtUtc = excluded.UpdatedAtUtc,
                DeletedAtUtc = excluded.DeletedAtUtc,
                LastModifiedByDeviceId = excluded.LastModifiedByDeviceId,
                SyncVersion = excluded.SyncVersion;
            """;
        cmd.Parameters.AddWithValue("$id", series.Id.ToString());
        cmd.Parameters.AddWithValue("$title", series.Title);
        cmd.Parameters.AddWithValue("$collectionId", series.CollectionId?.ToString() ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$dir", (int)series.DefaultDirection);
        cmd.Parameters.AddWithValue("$created", series.CreatedAtUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$updated", series.UpdatedAtUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$deleted", series.DeletedAtUtc?.ToString("O") ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$deviceId", series.LastModifiedByDeviceId);
        cmd.Parameters.AddWithValue("$syncVer", series.SyncVersion);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<Series>> GetSeriesAsync(Guid? collectionId = null, CancellationToken cancellationToken = default)
    {
        var list = new List<Series>();
        await using var conn = await _factoryProvider().OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        if (collectionId.HasValue)
        {
            cmd.CommandText = """
                SELECT Id, Title, CollectionId, DefaultDirection, CreatedAtUtc, UpdatedAtUtc, DeletedAtUtc, LastModifiedByDeviceId, SyncVersion
                FROM Series
                WHERE DeletedAtUtc IS NULL AND CollectionId = $collectionId
                ORDER BY Title COLLATE NOCASE ASC;
                """;
            cmd.Parameters.AddWithValue("$collectionId", collectionId.Value.ToString());
        }
        else
        {
            cmd.CommandText = """
                SELECT Id, Title, CollectionId, DefaultDirection, CreatedAtUtc, UpdatedAtUtc, DeletedAtUtc, LastModifiedByDeviceId, SyncVersion
                FROM Series
                WHERE DeletedAtUtc IS NULL
                ORDER BY Title COLLATE NOCASE ASC;
                """;
        }

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new Series
            {
                Id = Guid.Parse(reader.GetString(0)),
                Title = reader.GetString(1),
                CollectionId = reader.IsDBNull(2) ? null : Guid.Parse(reader.GetString(2)),
                DefaultDirection = (ReadingDirection)reader.GetInt32(3),
                CreatedAtUtc = DateTimeOffset.Parse(reader.GetString(4)),
                UpdatedAtUtc = DateTimeOffset.Parse(reader.GetString(5)),
                DeletedAtUtc = reader.IsDBNull(6) ? null : DateTimeOffset.Parse(reader.GetString(6)),
                LastModifiedByDeviceId = reader.GetString(7),
                SyncVersion = reader.GetInt64(8)
            });
        }

        return list;
    }

    public async Task UpsertVolumeAsync(Volume volume, CancellationToken cancellationToken = default)
    {
        await using var conn = await _factoryProvider().OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Volumes (
                Id, SeriesId, Title, DisplayOrder, VolumeLabel, FilePath, FileHash,
                ContentHash, PageHashesJson, PerceptualHashesJson, Format,
                PageCount, NeedsOrderReview, IsMissing, CoverPath, ThumbnailPath,
                CreatedAtUtc, UpdatedAtUtc, DeletedAtUtc, LastModifiedByDeviceId, SyncVersion
            )
            VALUES (
                $id, $seriesId, $title, $order, $label, $filePath, $fileHash,
                $contentHash, $pageHashes, $pHashes, $format,
                $pageCount, $needsReview, $isMissing, $coverPath, $thumbPath,
                $created, $updated, $deleted, $deviceId, $syncVer
            )
            ON CONFLICT(Id) DO UPDATE SET
                SeriesId = excluded.SeriesId,
                Title = excluded.Title,
                DisplayOrder = excluded.DisplayOrder,
                VolumeLabel = excluded.VolumeLabel,
                FilePath = excluded.FilePath,
                FileHash = excluded.FileHash,
                ContentHash = CASE WHEN excluded.ContentHash != '' THEN excluded.ContentHash ELSE Volumes.ContentHash END,
                PageHashesJson = COALESCE(excluded.PageHashesJson, Volumes.PageHashesJson),
                PerceptualHashesJson = COALESCE(excluded.PerceptualHashesJson, Volumes.PerceptualHashesJson),
                Format = excluded.Format,
                PageCount = excluded.PageCount,
                NeedsOrderReview = excluded.NeedsOrderReview,
                IsMissing = excluded.IsMissing,
                CoverPath = excluded.CoverPath,
                ThumbnailPath = excluded.ThumbnailPath,
                UpdatedAtUtc = excluded.UpdatedAtUtc,
                DeletedAtUtc = excluded.DeletedAtUtc,
                LastModifiedByDeviceId = excluded.LastModifiedByDeviceId,
                SyncVersion = excluded.SyncVersion;
            """;
        cmd.Parameters.AddWithValue("$id", volume.Id.ToString());
        cmd.Parameters.AddWithValue("$seriesId", volume.SeriesId.ToString());
        cmd.Parameters.AddWithValue("$title", volume.Title);
        cmd.Parameters.AddWithValue("$order", volume.DisplayOrder);
        cmd.Parameters.AddWithValue("$label", volume.VolumeLabel);
        cmd.Parameters.AddWithValue("$filePath", volume.FilePath);
        cmd.Parameters.AddWithValue("$fileHash", volume.FileHash.ToLowerInvariant());
        cmd.Parameters.AddWithValue("$contentHash", (volume.ContentHash ?? string.Empty).ToLowerInvariant());
        cmd.Parameters.AddWithValue("$pageHashes", (object?)volume.PageHashesJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$pHashes", (object?)volume.PerceptualHashesJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$format", (int)volume.Format);
        cmd.Parameters.AddWithValue("$pageCount", volume.PageCount);
        cmd.Parameters.AddWithValue("$needsReview", volume.NeedsOrderReview ? 1 : 0);
        cmd.Parameters.AddWithValue("$isMissing", volume.IsMissing ? 1 : 0);
        cmd.Parameters.AddWithValue("$coverPath", (object?)volume.CoverPath ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$thumbPath", (object?)volume.ThumbnailPath ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$created", volume.CreatedAtUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$updated", volume.UpdatedAtUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$deleted", volume.DeletedAtUtc?.ToString("O") ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$deviceId", volume.LastModifiedByDeviceId);
        cmd.Parameters.AddWithValue("$syncVer", volume.SyncVersion);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<Volume?> GetVolumeByIdAsync(Guid volumeId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _factoryProvider().OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = SelectVolumeSql + " WHERE Id = $id AND DeletedAtUtc IS NULL LIMIT 1;";
        cmd.Parameters.AddWithValue("$id", volumeId.ToString());

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadVolume(reader) : null;
    }

    public async Task<IReadOnlyList<Volume>> GetVolumesBySeriesAsync(Guid seriesId, CancellationToken cancellationToken = default)
    {
        var list = new List<Volume>();
        await using var conn = await _factoryProvider().OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = SelectVolumeSql + " WHERE SeriesId = $seriesId AND DeletedAtUtc IS NULL ORDER BY DisplayOrder ASC, Title COLLATE NOCASE ASC;";
        cmd.Parameters.AddWithValue("$seriesId", seriesId.ToString());

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(ReadVolume(reader));
        }

        return list;
    }

    public async Task<IReadOnlyList<Volume>> GetAllVolumesAsync(CancellationToken cancellationToken = default)
    {
        var list = new List<Volume>();
        await using var conn = await _factoryProvider().OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = SelectVolumeSql + " WHERE DeletedAtUtc IS NULL;";

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(ReadVolume(reader));
        }

        return list;
    }

    public async Task<Volume?> FindVolumeByHashAsync(string fileHash, CancellationToken cancellationToken = default)
    {
        await using var conn = await _factoryProvider().OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = SelectVolumeSql + " WHERE LOWER(FileHash) = $hash AND DeletedAtUtc IS NULL LIMIT 1;";
        cmd.Parameters.AddWithValue("$hash", fileHash.ToLowerInvariant());

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadVolume(reader) : null;
    }

    public async Task<Volume?> FindVolumeByContentHashAsync(string contentHash, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(contentHash)) return null;
        await using var conn = await _factoryProvider().OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = SelectVolumeSql + " WHERE LOWER(ContentHash) = $hash AND DeletedAtUtc IS NULL LIMIT 1;";
        cmd.Parameters.AddWithValue("$hash", contentHash.ToLowerInvariant());

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadVolume(reader) : null;
    }

    public async Task<Volume?> FindVolumeByPathAsync(string filePath, CancellationToken cancellationToken = default)
    {
        await using var conn = await _factoryProvider().OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = SelectVolumeSql + " WHERE FilePath = $path COLLATE NOCASE AND DeletedAtUtc IS NULL LIMIT 1;";
        cmd.Parameters.AddWithValue("$path", filePath);

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadVolume(reader) : null;
    }

    public async Task<Volume?> GetNextVolumeInSeriesAsync(Guid volumeId, CancellationToken cancellationToken = default)
    {
        var current = await GetVolumeByIdAsync(volumeId, cancellationToken).ConfigureAwait(false);
        if (current is null)
        {
            return null;
        }

        var volumes = await GetVolumesBySeriesAsync(current.SeriesId, cancellationToken).ConfigureAwait(false);
        for (int i = 0; i < volumes.Count; i++)
        {
            if (volumes[i].Id == volumeId && i + 1 < volumes.Count)
            {
                return volumes[i + 1];
            }
        }

        return null;
    }

    public async Task UpdateVolumeOrderAsync(Guid volumeId, double newOrder, string volumeLabel, bool needsReview, CancellationToken cancellationToken = default)
    {
        await using var conn = await _factoryProvider().OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE Volumes
            SET DisplayOrder = $order,
                VolumeLabel = $label,
                NeedsOrderReview = $needsReview,
                UpdatedAtUtc = $updated,
                SyncVersion = SyncVersion + 1
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$order", newOrder);
        cmd.Parameters.AddWithValue("$label", volumeLabel);
        cmd.Parameters.AddWithValue("$needsReview", needsReview ? 1 : 0);
        cmd.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$id", volumeId.ToString());
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task MarkVolumeMissingAsync(Guid volumeId, bool isMissing, CancellationToken cancellationToken = default)
    {
        await using var conn = await _factoryProvider().OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE Volumes SET IsMissing = $missing, UpdatedAtUtc = $updated WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$missing", isMissing ? 1 : 0);
        cmd.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$id", volumeId.ToString());
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateVolumePathAsync(Guid volumeId, string newFilePath, CancellationToken cancellationToken = default)
    {
        await using var conn = await _factoryProvider().OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE Volumes SET FilePath = $path, IsMissing = 0, UpdatedAtUtc = $updated WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$path", newFilePath);
        cmd.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$id", volumeId.ToString());
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task AttachLocalFileAsync(
        Guid volumeId,
        string filePath,
        string fileHash,
        string contentHash,
        string? pageHashesJson,
        string? perceptualHashesJson,
        DocumentFormat format,
        int pageCount,
        string? coverPath,
        string? thumbnailPath,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await _factoryProvider().OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE Volumes
            SET FilePath = $path,
                FileHash = CASE WHEN $fileHash != '' THEN $fileHash ELSE FileHash END,
                ContentHash = CASE WHEN $contentHash != '' THEN $contentHash ELSE ContentHash END,
                PageHashesJson = COALESCE($pageHashes, PageHashesJson),
                PerceptualHashesJson = COALESCE($pHashes, PerceptualHashesJson),
                Format = $format,
                PageCount = CASE WHEN $pageCount > 0 THEN $pageCount ELSE PageCount END,
                IsMissing = 0,
                CoverPath = COALESCE($coverPath, CoverPath),
                ThumbnailPath = COALESCE($thumbPath, ThumbnailPath),
                UpdatedAtUtc = $updated,
                SyncVersion = SyncVersion + 1
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$path", filePath);
        cmd.Parameters.AddWithValue("$fileHash", fileHash.ToLowerInvariant());
        cmd.Parameters.AddWithValue("$contentHash", (contentHash ?? string.Empty).ToLowerInvariant());
        cmd.Parameters.AddWithValue("$pageHashes", (object?)pageHashesJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$pHashes", (object?)perceptualHashesJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$format", (int)format);
        cmd.Parameters.AddWithValue("$pageCount", pageCount);
        cmd.Parameters.AddWithValue("$coverPath", (object?)coverPath ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$thumbPath", (object?)thumbnailPath ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$id", volumeId.ToString());
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteVolumeAsync(Guid volumeId, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow.ToString("O");
        await using var conn = await _factoryProvider().OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE Volumes
            SET DeletedAtUtc = $now, UpdatedAtUtc = $now, SyncVersion = SyncVersion + 1
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$now", now);
        cmd.Parameters.AddWithValue("$id", volumeId.ToString());
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private const string SelectVolumeSql = """
        SELECT Id, SeriesId, Title, DisplayOrder, VolumeLabel, FilePath, FileHash, Format,
               PageCount, NeedsOrderReview, IsMissing, CoverPath, ThumbnailPath,
               CreatedAtUtc, UpdatedAtUtc, DeletedAtUtc, LastModifiedByDeviceId, SyncVersion,
               ContentHash, PageHashesJson, PerceptualHashesJson
        FROM Volumes
        """;

    private static Volume ReadVolume(SqliteDataReader reader) => new()
    {
        Id = Guid.Parse(reader.GetString(0)),
        SeriesId = Guid.Parse(reader.GetString(1)),
        Title = reader.GetString(2),
        DisplayOrder = reader.GetDouble(3),
        VolumeLabel = reader.GetString(4),
        FilePath = reader.GetString(5),
        FileHash = reader.GetString(6),
        Format = (DocumentFormat)reader.GetInt32(7),
        PageCount = reader.GetInt32(8),
        NeedsOrderReview = reader.GetInt32(9) != 0,
        IsMissing = reader.GetInt32(10) != 0,
        CoverPath = reader.IsDBNull(11) ? null : reader.GetString(11),
        ThumbnailPath = reader.IsDBNull(12) ? null : reader.GetString(12),
        CreatedAtUtc = DateTimeOffset.Parse(reader.GetString(13)),
        UpdatedAtUtc = DateTimeOffset.Parse(reader.GetString(14)),
        DeletedAtUtc = reader.IsDBNull(15) ? null : DateTimeOffset.Parse(reader.GetString(15)),
        LastModifiedByDeviceId = reader.GetString(16),
        SyncVersion = reader.GetInt64(17),
        ContentHash = reader.IsDBNull(18) ? string.Empty : reader.GetString(18),
        PageHashesJson = reader.IsDBNull(19) ? null : reader.GetString(19),
        PerceptualHashesJson = reader.IsDBNull(20) ? null : reader.GetString(20)
    };
}
