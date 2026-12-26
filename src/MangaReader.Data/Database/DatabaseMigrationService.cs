using Microsoft.Data.Sqlite;

namespace MangaReader.Data.Database;

public static class DatabaseMigrationService
{
    /// <summary>
    /// Migra la base de datos heredada (%LOCALAPPDATA%\MangaReader\mangareader.db) hacia
    /// el perfil de invitado (profiles\guest\mangareader.db) verificando integridad y conteos.
    /// Nunca sobrescribe ni elimina el archivo original.
    /// </summary>
    public static async Task<bool> MigrateLegacyDatabaseToGuestIfNeededAsync(
        string legacyDbPath,
        string guestDbPath,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(legacyDbPath) || File.Exists(guestDbPath))
        {
            return false;
        }

        string? guestDir = Path.GetDirectoryName(guestDbPath);
        if (!string.IsNullOrWhiteSpace(guestDir))
        {
            Directory.CreateDirectory(guestDir);
        }

        string tempCopyPath = guestDbPath + ".migrating";
        if (File.Exists(tempCopyPath))
        {
            File.Delete(tempCopyPath);
        }

        // Volcar cambios pendientes WAL del archivo original antes de copiar.
        SqliteConnection.ClearAllPools();
        File.Copy(legacyDbPath, tempCopyPath, overwrite: true);

        if (File.Exists(legacyDbPath + "-wal"))
        {
            File.Copy(legacyDbPath + "-wal", tempCopyPath + "-wal", overwrite: true);
        }

        if (File.Exists(legacyDbPath + "-shm"))
        {
            File.Copy(legacyDbPath + "-shm", tempCopyPath + "-shm", overwrite: true);
        }

        bool valid = await VerifyDatabaseMatchesAsync(legacyDbPath, tempCopyPath, cancellationToken)
            .ConfigureAwait(false);

        SqliteConnection.ClearAllPools();

        if (!valid)
        {
            if (File.Exists(tempCopyPath)) File.Delete(tempCopyPath);
            if (File.Exists(tempCopyPath + "-wal")) File.Delete(tempCopyPath + "-wal");
            if (File.Exists(tempCopyPath + "-shm")) File.Delete(tempCopyPath + "-shm");
            return false;
        }

        File.Move(tempCopyPath, guestDbPath, overwrite: false);
        if (File.Exists(tempCopyPath + "-wal"))
            File.Move(tempCopyPath + "-wal", guestDbPath + "-wal", overwrite: true);
        if (File.Exists(tempCopyPath + "-shm"))
            File.Move(tempCopyPath + "-shm", guestDbPath + "-shm", overwrite: true);

        // El archivo legacy original queda intacto como respaldo seguro.
        return true;
    }

    private static async Task<bool> VerifyDatabaseMatchesAsync(
        string sourcePath,
        string copyPath,
        CancellationToken cancellationToken)
    {
        try
        {
            var srcFactory = new SqliteConnectionFactory(sourcePath);
            var dstFactory = new SqliteConnectionFactory(copyPath);

            await using var dstConn = await dstFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (var integrity = dstConn.CreateCommand())
            {
                integrity.CommandText = "PRAGMA integrity_check;";
                var result = await integrity.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
                if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            await using var srcConn = await srcFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            string[] tables = ["Collections", "Series", "Volumes", "ReadingProgress", "ReadingEvents", "Preferences"];
            foreach (var table in tables)
            {
                long srcCount = await GetTableCountIfExistsAsync(srcConn, table, cancellationToken).ConfigureAwait(false);
                long dstCount = await GetTableCountIfExistsAsync(dstConn, table, cancellationToken).ConfigureAwait(false);
                if (srcCount != dstCount)
                {
                    return false;
                }
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<long> GetTableCountIfExistsAsync(SqliteConnection conn, string table, CancellationToken ct)
    {
        await using var existsCmd = conn.CreateCommand();
        existsCmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=$name;";
        existsCmd.Parameters.AddWithValue("$name", table);
        long exists = (long)(await existsCmd.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L);
        if (exists == 0)
        {
            return 0;
        }

        await using var countCmd = conn.CreateCommand();
        countCmd.CommandText = $"SELECT COUNT(*) FROM {table};";
        return (long)(await countCmd.ExecuteScalarAsync(ct).ConfigureAwait(false) ?? 0L);
    }
}
