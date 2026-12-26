using MangaReader.Core.Abstractions;
using MangaReader.Core.Models;
using MangaReader.Data.Database;

namespace MangaReader.Data.Repositories;

public sealed class ProgressRepository : IProgressRepository
{
    private readonly Func<SqliteConnectionFactory> _factoryProvider;

    public ProgressRepository(ProfileConnectionAccessor accessor)
    {
        _factoryProvider = () => accessor.CurrentFactory;
    }

    public ProgressRepository(SqliteConnectionFactory connectionFactory)
    {
        _factoryProvider = () => connectionFactory;
    }

    public async Task<ReadingProgress?> GetProgressAsync(Guid volumeId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _factoryProvider().OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, VolumeId, LastPageIndex, HighestPageReached, TotalPages, CompletionPercent,
                   IsStarted, FirstValidReadAtUtc, LastReadAtUtc, UpdatedAtUtc, DeletedAtUtc,
                   LastModifiedByDeviceId, SyncVersion
            FROM ReadingProgress
            WHERE VolumeId = $volumeId AND DeletedAtUtc IS NULL
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$volumeId", volumeId.ToString());

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new ReadingProgress
        {
            Id = Guid.Parse(reader.GetString(0)),
            VolumeId = Guid.Parse(reader.GetString(1)),
            LastPageIndex = reader.GetInt32(2),
            HighestPageReached = reader.GetInt32(3),
            TotalPages = reader.GetInt32(4),
            CompletionPercent = reader.GetDouble(5),
            IsStarted = reader.GetInt32(6) != 0,
            FirstValidReadAtUtc = reader.IsDBNull(7) ? null : DateTimeOffset.Parse(reader.GetString(7)),
            LastReadAtUtc = reader.IsDBNull(8) ? null : DateTimeOffset.Parse(reader.GetString(8)),
            UpdatedAtUtc = DateTimeOffset.Parse(reader.GetString(9)),
            DeletedAtUtc = reader.IsDBNull(10) ? null : DateTimeOffset.Parse(reader.GetString(10)),
            LastModifiedByDeviceId = reader.GetString(11),
            SyncVersion = reader.GetInt64(12)
        };
    }

    public async Task SaveProgressAndEventsAsync(
        ReadingProgress progress,
        IReadOnlyList<ReadingEvent> events,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await _factoryProvider().OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = (Microsoft.Data.Sqlite.SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO ReadingProgress (
                    Id, VolumeId, LastPageIndex, HighestPageReached, TotalPages, CompletionPercent,
                    IsStarted, FirstValidReadAtUtc, LastReadAtUtc, UpdatedAtUtc, DeletedAtUtc,
                    LastModifiedByDeviceId, SyncVersion
                )
                VALUES (
                    $id, $volumeId, $lastPage, $highest, $total, $percent,
                    $isStarted, $firstValid, $lastRead, $updated, $deleted,
                    $deviceId, $syncVer
                )
                ON CONFLICT(VolumeId) DO UPDATE SET
                    LastPageIndex = excluded.LastPageIndex,
                    HighestPageReached = excluded.HighestPageReached,
                    TotalPages = excluded.TotalPages,
                    CompletionPercent = excluded.CompletionPercent,
                    IsStarted = excluded.IsStarted,
                    FirstValidReadAtUtc = COALESCE(ReadingProgress.FirstValidReadAtUtc, excluded.FirstValidReadAtUtc),
                    LastReadAtUtc = excluded.LastReadAtUtc,
                    UpdatedAtUtc = excluded.UpdatedAtUtc,
                    DeletedAtUtc = excluded.DeletedAtUtc,
                    LastModifiedByDeviceId = excluded.LastModifiedByDeviceId,
                    SyncVersion = excluded.SyncVersion;
                """;
            cmd.Parameters.AddWithValue("$id", progress.Id.ToString());
            cmd.Parameters.AddWithValue("$volumeId", progress.VolumeId.ToString());
            cmd.Parameters.AddWithValue("$lastPage", progress.LastPageIndex);
            cmd.Parameters.AddWithValue("$highest", progress.HighestPageReached);
            cmd.Parameters.AddWithValue("$total", progress.TotalPages);
            cmd.Parameters.AddWithValue("$percent", progress.CompletionPercent);
            cmd.Parameters.AddWithValue("$isStarted", progress.IsStarted ? 1 : 0);
            cmd.Parameters.AddWithValue("$firstValid", progress.FirstValidReadAtUtc?.ToString("O") ?? (object)DBNull.Value);
            cmd.Parameters.AddWithValue("$lastRead", progress.LastReadAtUtc?.ToString("O") ?? (object)DBNull.Value);
            cmd.Parameters.AddWithValue("$updated", progress.UpdatedAtUtc.ToString("O"));
            cmd.Parameters.AddWithValue("$deleted", progress.DeletedAtUtc?.ToString("O") ?? (object)DBNull.Value);
            cmd.Parameters.AddWithValue("$deviceId", progress.LastModifiedByDeviceId);
            cmd.Parameters.AddWithValue("$syncVer", progress.SyncVersion);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        foreach (var ev in events)
        {
            await using var evCmd = conn.CreateCommand();
            evCmd.Transaction = tx;
            evCmd.CommandText = """
                INSERT INTO ReadingEvents (Id, VolumeId, EventType, PageIndex, OccurredAtUtc, DeviceId)
                VALUES ($id, $volumeId, $type, $page, $occurred, $deviceId);
                """;
            evCmd.Parameters.AddWithValue("$id", ev.Id.ToString());
            evCmd.Parameters.AddWithValue("$volumeId", ev.VolumeId.ToString());
            evCmd.Parameters.AddWithValue("$type", (int)ev.EventType);
            evCmd.Parameters.AddWithValue("$page", ev.PageIndex);
            evCmd.Parameters.AddWithValue("$occurred", ev.OccurredAtUtc.ToString("O"));
            evCmd.Parameters.AddWithValue("$deviceId", ev.DeviceId);
            await evCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ActiveReadingCardItem>> GetTopActiveReadingsAsync(
        int limit = 5,
        CancellationToken cancellationToken = default)
    {
        var list = new List<ActiveReadingCardItem>();
        await using var conn = await _factoryProvider().OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT v.Id, s.Title, v.VolumeLabel, v.CoverPath, p.CompletionPercent, p.LastReadAtUtc
            FROM ReadingProgress p
            INNER JOIN Volumes v ON v.Id = p.VolumeId
            INNER JOIN Series s ON s.Id = v.SeriesId
            WHERE p.IsStarted = 1
              AND p.LastReadAtUtc IS NOT NULL
              AND p.DeletedAtUtc IS NULL
              AND v.DeletedAtUtc IS NULL
              AND s.DeletedAtUtc IS NULL
            ORDER BY p.LastReadAtUtc DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", limit);

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new ActiveReadingCardItem(
                VolumeId: Guid.Parse(reader.GetString(0)),
                SeriesTitle: reader.GetString(1),
                VolumeLabel: reader.GetString(2),
                CoverPath: reader.IsDBNull(3) ? null : reader.GetString(3),
                CompletionPercent: (int)Math.Round(reader.GetDouble(4), MidpointRounding.AwayFromZero),
                LastReadAtUtc: DateTimeOffset.Parse(reader.GetString(5))));
        }

        return list;
    }
}
