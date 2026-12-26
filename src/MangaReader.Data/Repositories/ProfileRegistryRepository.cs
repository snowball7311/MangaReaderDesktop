using MangaReader.Core.Abstractions;
using MangaReader.Core.Enums;
using MangaReader.Core.Models;
using MangaReader.Data.Database;
using Microsoft.Data.Sqlite;

namespace MangaReader.Data.Repositories;

public sealed class ProfileRegistryRepository : IProfileRegistryRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public ProfileRegistryRepository(string registryDatabasePath)
    {
        _connectionFactory = new SqliteConnectionFactory(registryDatabasePath);
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS Profiles (
                    Id TEXT PRIMARY KEY,
                    Provider INTEGER NOT NULL,
                    ExternalSubjectId TEXT NOT NULL,
                    DisplayName TEXT NOT NULL,
                    Email TEXT NOT NULL DEFAULT '',
                    Bio TEXT NOT NULL DEFAULT '',
                    AvatarPath TEXT NULL,
                    StorageFolderName TEXT NOT NULL UNIQUE,
                    CreatedAtUtc TEXT NOT NULL,
                    LastUsedAtUtc TEXT NOT NULL
                );

                CREATE UNIQUE INDEX IF NOT EXISTS IX_Profiles_Provider_Subject
                ON Profiles(Provider, ExternalSubjectId);
                """;
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        // Migración segura para instalaciones existentes que no tenían Bio ni AvatarPath.
        await EnsureColumnExistsAsync(conn, "Profiles", "Bio", "TEXT NOT NULL DEFAULT ''", cancellationToken).ConfigureAwait(false);
        await EnsureColumnExistsAsync(conn, "Profiles", "AvatarPath", "TEXT NULL", cancellationToken).ConfigureAwait(false);
    }

    private static async Task EnsureColumnExistsAsync(
        SqliteConnection conn,
        string table,
        string column,
        string definition,
        CancellationToken cancellationToken)
    {
        bool exists = false;
        await using (var pragma = conn.CreateCommand())
        {
            pragma.CommandText = $"PRAGMA table_info({table});";
            await using var reader = await pragma.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                {
                    exists = true;
                    break;
                }
            }
        }

        if (!exists)
        {
            await using var alter = conn.CreateCommand();
            alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {definition};";
            await alter.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<UserProfile> GetOrCreateGuestProfileAsync(CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        var existing = await FindByProviderSubjectAsync(AuthProviderType.Guest, "local-guest", cancellationToken)
            .ConfigureAwait(false);
        if (existing is not null)
        {
            return existing;
        }

        var guest = new UserProfile
        {
            Id = Guid.Parse("00000000-0000-0000-0000-000000000001"),
            Provider = AuthProviderType.Guest,
            ExternalSubjectId = "local-guest",
            DisplayName = "Invitado",
            Email = string.Empty,
            Bio = string.Empty,
            AvatarPath = null,
            StorageFolderName = "guest",
            CreatedAtUtc = DateTimeOffset.UtcNow,
            LastUsedAtUtc = DateTimeOffset.UtcNow
        };

        await UpsertProfileAsync(guest, cancellationToken).ConfigureAwait(false);
        return guest;
    }

    public async Task<UserProfile?> FindByProviderSubjectAsync(
        AuthProviderType provider,
        string externalSubjectId,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, Provider, ExternalSubjectId, DisplayName, Email, Bio, AvatarPath, StorageFolderName, CreatedAtUtc, LastUsedAtUtc
            FROM Profiles
            WHERE Provider = $provider AND ExternalSubjectId = $sub
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$provider", (int)provider);
        cmd.Parameters.AddWithValue("$sub", externalSubjectId);

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadProfile(reader) : null;
    }

    public async Task UpsertProfileAsync(UserProfile profile, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Profiles (Id, Provider, ExternalSubjectId, DisplayName, Email, Bio, AvatarPath, StorageFolderName, CreatedAtUtc, LastUsedAtUtc)
            VALUES ($id, $provider, $sub, $name, $email, $bio, $avatar, $folder, $created, $lastUsed)
            ON CONFLICT(Id) DO UPDATE SET
                DisplayName = excluded.DisplayName,
                Email = excluded.Email,
                Bio = excluded.Bio,
                AvatarPath = excluded.AvatarPath,
                LastUsedAtUtc = excluded.LastUsedAtUtc;
            """;
        cmd.Parameters.AddWithValue("$id", profile.Id.ToString());
        cmd.Parameters.AddWithValue("$provider", (int)profile.Provider);
        cmd.Parameters.AddWithValue("$sub", profile.ExternalSubjectId);
        cmd.Parameters.AddWithValue("$name", profile.DisplayName);
        cmd.Parameters.AddWithValue("$email", profile.Email);
        cmd.Parameters.AddWithValue("$bio", profile.Bio ?? string.Empty);
        cmd.Parameters.AddWithValue("$avatar", (object?)profile.AvatarPath ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$folder", profile.StorageFolderName);
        cmd.Parameters.AddWithValue("$created", profile.CreatedAtUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$lastUsed", profile.LastUsedAtUtc.ToString("O"));
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<UserProfile>> GetProfilesAsync(CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        var list = new List<UserProfile>();
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, Provider, ExternalSubjectId, DisplayName, Email, Bio, AvatarPath, StorageFolderName, CreatedAtUtc, LastUsedAtUtc
            FROM Profiles
            ORDER BY LastUsedAtUtc DESC;
            """;

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(ReadProfile(reader));
        }

        return list;
    }

    public async Task UpdateDisplayNameAsync(Guid profileId, string displayName, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE Profiles SET DisplayName = $name WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$name", displayName.Trim());
        cmd.Parameters.AddWithValue("$id", profileId.ToString());
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateProfileDetailsAsync(
        Guid profileId,
        string displayName,
        string bio,
        string? avatarPath,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken).ConfigureAwait(false);

        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE Profiles
            SET DisplayName = $name,
                Bio = $bio,
                AvatarPath = $avatar
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$name", displayName.Trim());
        cmd.Parameters.AddWithValue("$bio", (bio ?? string.Empty).Trim());
        cmd.Parameters.AddWithValue("$avatar", (object?)avatarPath ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$id", profileId.ToString());
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static UserProfile ReadProfile(SqliteDataReader reader) => new()
    {
        Id = Guid.Parse(reader.GetString(0)),
        Provider = (AuthProviderType)reader.GetInt32(1),
        ExternalSubjectId = reader.GetString(2),
        DisplayName = reader.GetString(3),
        Email = reader.GetString(4),
        Bio = reader.IsDBNull(5) ? string.Empty : reader.GetString(5),
        AvatarPath = reader.IsDBNull(6) ? null : reader.GetString(6),
        StorageFolderName = reader.GetString(7),
        CreatedAtUtc = DateTimeOffset.Parse(reader.GetString(8)),
        LastUsedAtUtc = DateTimeOffset.Parse(reader.GetString(9))
    };
}
