namespace MangaReader.Data.Database;

public sealed class SchemaInitializer
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public SchemaInitializer(SqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS Collections (
                Id TEXT PRIMARY KEY,
                Name TEXT NOT NULL,
                Description TEXT NULL,
                ParentCollectionId TEXT NULL,
                CreatedAtUtc TEXT NOT NULL,
                UpdatedAtUtc TEXT NOT NULL,
                DeletedAtUtc TEXT NULL,
                LastModifiedByDeviceId TEXT NOT NULL,
                SyncVersion INTEGER NOT NULL DEFAULT 0,
                FOREIGN KEY (ParentCollectionId) REFERENCES Collections(Id) ON DELETE SET NULL
            );

            CREATE TABLE IF NOT EXISTS Series (
                Id TEXT PRIMARY KEY,
                Title TEXT NOT NULL,
                CollectionId TEXT NULL,
                DefaultDirection INTEGER NOT NULL DEFAULT 0,
                CreatedAtUtc TEXT NOT NULL,
                UpdatedAtUtc TEXT NOT NULL,
                DeletedAtUtc TEXT NULL,
                LastModifiedByDeviceId TEXT NOT NULL,
                SyncVersion INTEGER NOT NULL DEFAULT 0,
                FOREIGN KEY (CollectionId) REFERENCES Collections(Id) ON DELETE SET NULL
            );

            CREATE TABLE IF NOT EXISTS Volumes (
                Id TEXT PRIMARY KEY,
                SeriesId TEXT NOT NULL,
                Title TEXT NOT NULL,
                DisplayOrder REAL NOT NULL DEFAULT 0,
                VolumeLabel TEXT NOT NULL DEFAULT '',
                FilePath TEXT NOT NULL,
                FileHash TEXT NOT NULL,
                Format INTEGER NOT NULL,
                PageCount INTEGER NOT NULL DEFAULT 0,
                NeedsOrderReview INTEGER NOT NULL DEFAULT 0,
                IsMissing INTEGER NOT NULL DEFAULT 0,
                CoverPath TEXT NULL,
                ThumbnailPath TEXT NULL,
                CreatedAtUtc TEXT NOT NULL,
                UpdatedAtUtc TEXT NOT NULL,
                DeletedAtUtc TEXT NULL,
                LastModifiedByDeviceId TEXT NOT NULL,
                SyncVersion INTEGER NOT NULL DEFAULT 0,
                FOREIGN KEY (SeriesId) REFERENCES Series(Id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS IX_Volumes_SeriesId_DisplayOrder ON Volumes(SeriesId, DisplayOrder);
            CREATE INDEX IF NOT EXISTS IX_Volumes_FileHash ON Volumes(FileHash);

            CREATE TABLE IF NOT EXISTS ReadingProgress (
                Id TEXT PRIMARY KEY,
                VolumeId TEXT NOT NULL UNIQUE,
                LastPageIndex INTEGER NOT NULL DEFAULT 0,
                HighestPageReached INTEGER NOT NULL DEFAULT 0,
                TotalPages INTEGER NOT NULL DEFAULT 0,
                CompletionPercent REAL NOT NULL DEFAULT 0,
                IsStarted INTEGER NOT NULL DEFAULT 0,
                FirstValidReadAtUtc TEXT NULL,
                LastReadAtUtc TEXT NULL,
                UpdatedAtUtc TEXT NOT NULL,
                DeletedAtUtc TEXT NULL,
                LastModifiedByDeviceId TEXT NOT NULL,
                SyncVersion INTEGER NOT NULL DEFAULT 0,
                FOREIGN KEY (VolumeId) REFERENCES Volumes(Id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS IX_ReadingProgress_Active ON ReadingProgress(IsStarted, LastReadAtUtc DESC);

            CREATE TABLE IF NOT EXISTS ReadingEvents (
                Id TEXT PRIMARY KEY,
                VolumeId TEXT NOT NULL,
                EventType INTEGER NOT NULL,
                PageIndex INTEGER NOT NULL,
                OccurredAtUtc TEXT NOT NULL,
                DeviceId TEXT NOT NULL,
                FOREIGN KEY (VolumeId) REFERENCES Volumes(Id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS ReadingSessions (
                Id TEXT PRIMARY KEY,
                VolumeId TEXT NOT NULL,
                StartedAtUtc TEXT NOT NULL,
                LastHeartbeatUtc TEXT NOT NULL,
                EndedAtUtc TEXT NULL,
                ActiveSeconds INTEGER NOT NULL DEFAULT 0,
                EndReason INTEGER NOT NULL DEFAULT 0,
                FOREIGN KEY (VolumeId) REFERENCES Volumes(Id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS IX_ReadingSessions_VolumeId ON ReadingSessions(VolumeId);
            CREATE INDEX IF NOT EXISTS IX_ReadingSessions_StartedAtUtc ON ReadingSessions(StartedAtUtc DESC);

            CREATE TABLE IF NOT EXISTS Preferences (
                Key TEXT PRIMARY KEY,
                Value TEXT NOT NULL,
                Scope INTEGER NOT NULL DEFAULT 0,
                UpdatedAtUtc TEXT NOT NULL
            );
            """;

        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        // Migración segura para bases existentes: agregar columnas de huellas multinivel si faltan.
        var existingCols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var info = connection.CreateCommand())
        {
            info.CommandText = "PRAGMA table_info(Volumes);";
            await using var reader = await info.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                existingCols.Add(reader.GetString(1));
            }
        }

        string[] migrations =
        [
            existingCols.Contains("ContentHash") ? string.Empty : "ALTER TABLE Volumes ADD COLUMN ContentHash TEXT NOT NULL DEFAULT '';",
            existingCols.Contains("PageHashesJson") ? string.Empty : "ALTER TABLE Volumes ADD COLUMN PageHashesJson TEXT NULL;",
            existingCols.Contains("PerceptualHashesJson") ? string.Empty : "ALTER TABLE Volumes ADD COLUMN PerceptualHashesJson TEXT NULL;"
        ];

        foreach (var sql in migrations)
        {
            if (string.IsNullOrWhiteSpace(sql)) continue;
            await using var alter = connection.CreateCommand();
            alter.CommandText = sql;
            await alter.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var idx = connection.CreateCommand())
        {
            idx.CommandText = "CREATE INDEX IF NOT EXISTS IX_Volumes_ContentHash ON Volumes(ContentHash);";
            await idx.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
