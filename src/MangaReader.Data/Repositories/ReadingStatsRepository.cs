using MangaReader.Core.Abstractions;
using MangaReader.Core.Enums;
using MangaReader.Core.Models;
using MangaReader.Data.Database;

namespace MangaReader.Data.Repositories;

public sealed class ReadingStatsRepository : IReadingStatsRepository
{
    private readonly Func<SqliteConnectionFactory> _factoryProvider;

    public ReadingStatsRepository(ProfileConnectionAccessor accessor)
    {
        _factoryProvider = () => accessor.CurrentFactory;
    }

    public ReadingStatsRepository(SqliteConnectionFactory factory)
    {
        _factoryProvider = () => factory;
    }

    public async Task StartSessionAsync(ReadingSession session, CancellationToken cancellationToken = default)
    {
        await using var conn = await _factoryProvider().OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO ReadingSessions (Id, VolumeId, StartedAtUtc, LastHeartbeatUtc, EndedAtUtc, ActiveSeconds, EndReason)
            VALUES ($id, $volId, $started, $heartbeat, NULL, $secs, $reason);
            """;
        cmd.Parameters.AddWithValue("$id", session.Id.ToString());
        cmd.Parameters.AddWithValue("$volId", session.VolumeId.ToString());
        cmd.Parameters.AddWithValue("$started", session.StartedAtUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$heartbeat", session.LastHeartbeatUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$secs", session.ActiveSeconds);
        cmd.Parameters.AddWithValue("$reason", (int)ReadingSessionEndReason.Active);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateSessionHeartbeatAsync(
        Guid sessionId,
        long activeSeconds,
        DateTimeOffset heartbeatUtc,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await _factoryProvider().OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE ReadingSessions
            SET ActiveSeconds = $secs, LastHeartbeatUtc = $hb
            WHERE Id = $id AND EndedAtUtc IS NULL;
            """;
        cmd.Parameters.AddWithValue("$secs", activeSeconds);
        cmd.Parameters.AddWithValue("$hb", heartbeatUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$id", sessionId.ToString());
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task EndSessionAsync(
        Guid sessionId,
        long activeSeconds,
        DateTimeOffset endedAtUtc,
        ReadingSessionEndReason reason,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await _factoryProvider().OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE ReadingSessions
            SET ActiveSeconds = $secs,
                LastHeartbeatUtc = $ended,
                EndedAtUtc = $ended,
                EndReason = $reason
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$secs", activeSeconds);
        cmd.Parameters.AddWithValue("$ended", endedAtUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$reason", (int)reason);
        cmd.Parameters.AddWithValue("$id", sessionId.ToString());
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> RecoverInterruptedSessionsAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await _factoryProvider().OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE ReadingSessions
            SET EndedAtUtc = LastHeartbeatUtc,
                EndReason = $reason
            WHERE EndedAtUtc IS NULL;
            """;
        cmd.Parameters.AddWithValue("$reason", (int)ReadingSessionEndReason.AppCrashRecovered);
        return await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<ReadingStatsSummary> GetStatsSummaryAsync(
        int historyLimit = 100_000,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await _factoryProvider().OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        // 1. Total global calculado una sola vez desde ReadingSessions (cero doble conteo).
        long totalSeconds = 0;
        int totalSessions = 0;
        await using (var totalCmd = conn.CreateCommand())
        {
            totalCmd.CommandText = """
                SELECT COALESCE(SUM(ActiveSeconds), 0), COUNT(*)
                FROM ReadingSessions
                WHERE ActiveSeconds > 0;
                """;
            await using var reader = await totalCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                totalSeconds = reader.GetInt64(0);
                totalSessions = reader.GetInt32(1);
            }
        }

        // 2. Desglose por serie / manga.
        var bySeries = new List<SeriesReadingStat>();
        await using (var seriesCmd = conn.CreateCommand())
        {
            seriesCmd.CommandText = """
                SELECT s.Id, s.Title, c.Name, COALESCE(SUM(rs.ActiveSeconds), 0), COUNT(rs.Id)
                FROM ReadingSessions rs
                INNER JOIN Volumes v ON v.Id = rs.VolumeId
                INNER JOIN Series s ON s.Id = v.SeriesId
                LEFT JOIN Collections c ON c.Id = s.CollectionId AND c.DeletedAtUtc IS NULL
                WHERE rs.ActiveSeconds > 0
                GROUP BY s.Id, s.Title, c.Name
                ORDER BY SUM(rs.ActiveSeconds) DESC;
                """;
            await using var reader = await seriesCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                bySeries.Add(new SeriesReadingStat(
                    SeriesId: Guid.Parse(reader.GetString(0)),
                    SeriesTitle: reader.GetString(1),
                    CollectionName: reader.IsDBNull(2) ? null : reader.GetString(2),
                    TotalSeconds: reader.GetInt64(3),
                    SessionCount: reader.GetInt32(4)));
            }
        }

        // 3. Desglose por carpeta / colección derivado desde las mismas sesiones (sin duplicar).
        var byCollection = new List<CollectionReadingStat>();
        await using (var colCmd = conn.CreateCommand())
        {
            colCmd.CommandText = """
                SELECT c.Id, COALESCE(c.Name, 'Sin colección'), COALESCE(SUM(rs.ActiveSeconds), 0), COUNT(DISTINCT s.Id)
                FROM ReadingSessions rs
                INNER JOIN Volumes v ON v.Id = rs.VolumeId
                INNER JOIN Series s ON s.Id = v.SeriesId
                LEFT JOIN Collections c ON c.Id = s.CollectionId AND c.DeletedAtUtc IS NULL
                WHERE rs.ActiveSeconds > 0
                GROUP BY c.Id, COALESCE(c.Name, 'Sin colección')
                ORDER BY SUM(rs.ActiveSeconds) DESC;
                """;
            await using var reader = await colCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                byCollection.Add(new CollectionReadingStat(
                    CollectionId: reader.IsDBNull(0) ? null : Guid.Parse(reader.GetString(0)),
                    CollectionName: reader.GetString(1),
                    TotalSeconds: reader.GetInt64(2),
                    SeriesCount: reader.GetInt32(3)));
            }
        }

        // 4. Historial reciente.
        var history = new List<ReadingHistoryItem>();
        await using (var histCmd = conn.CreateCommand())
        {
            histCmd.CommandText = """
                SELECT rs.Id, rs.VolumeId, s.Title, v.VolumeLabel, c.Name, rs.StartedAtUtc, rs.ActiveSeconds, rs.EndReason
                FROM ReadingSessions rs
                INNER JOIN Volumes v ON v.Id = rs.VolumeId
                INNER JOIN Series s ON s.Id = v.SeriesId
                LEFT JOIN Collections c ON c.Id = s.CollectionId AND c.DeletedAtUtc IS NULL
                WHERE rs.ActiveSeconds > 0
                ORDER BY rs.StartedAtUtc DESC
                LIMIT $limit;
                """;
            histCmd.Parameters.AddWithValue("$limit", historyLimit);
            await using var reader = await histCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                history.Add(new ReadingHistoryItem(
                    SessionId: Guid.Parse(reader.GetString(0)),
                    VolumeId: Guid.Parse(reader.GetString(1)),
                    SeriesTitle: reader.GetString(2),
                    VolumeLabel: reader.GetString(3),
                    CollectionName: reader.IsDBNull(4) ? null : reader.GetString(4),
                    StartedAtUtc: DateTimeOffset.Parse(reader.GetString(5), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind),
                    ActiveSeconds: reader.GetInt64(6),
                    EndReason: (ReadingSessionEndReason)reader.GetInt32(7)));
            }
        }

        return new ReadingStatsSummary(totalSeconds, totalSessions, bySeries, byCollection, history);
    }
}
