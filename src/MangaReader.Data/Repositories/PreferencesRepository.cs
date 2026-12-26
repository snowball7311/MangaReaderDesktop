using MangaReader.Core.Abstractions;
using MangaReader.Core.Enums;
using MangaReader.Data.Database;

namespace MangaReader.Data.Repositories;

public sealed class PreferencesRepository : IPreferencesRepository
{
    private readonly Func<SqliteConnectionFactory> _factoryProvider;

    public PreferencesRepository(ProfileConnectionAccessor accessor)
    {
        _factoryProvider = () => accessor.CurrentFactory;
    }

    public PreferencesRepository(SqliteConnectionFactory connectionFactory)
    {
        _factoryProvider = () => connectionFactory;
    }

    public async Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        await using var conn = await _factoryProvider().OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Value FROM Preferences WHERE Key = $key LIMIT 1;";
        cmd.Parameters.AddWithValue("$key", key);
        return await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
    }

    public async Task SetAsync(
        string key,
        string value,
        PreferenceScope scope = PreferenceScope.Global,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await _factoryProvider().OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Preferences (Key, Value, Scope, UpdatedAtUtc)
            VALUES ($key, $value, $scope, $updated)
            ON CONFLICT(Key) DO UPDATE SET
                Value = excluded.Value,
                Scope = excluded.Scope,
                UpdatedAtUtc = excluded.UpdatedAtUtc;
            """;
        cmd.Parameters.AddWithValue("$key", key);
        cmd.Parameters.AddWithValue("$value", value);
        cmd.Parameters.AddWithValue("$scope", (int)scope);
        cmd.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToString("O"));
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
