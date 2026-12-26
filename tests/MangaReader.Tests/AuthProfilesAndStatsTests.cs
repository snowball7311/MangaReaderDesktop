using MangaReader.Auth.Configuration;
using MangaReader.Core.Enums;
using MangaReader.Core.Models;
using MangaReader.Data.Database;
using MangaReader.Data.Repositories;
using Microsoft.Data.Sqlite;
using Xunit;

namespace MangaReader.Tests;

public sealed class AuthProfilesAndStatsTests
{
    [Fact]
    public async Task LegacyMigration_CopiesToGuestAndPreservesOriginalUntouched()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"mangareader_mig_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        var legacyDb = Path.Combine(tempRoot, "mangareader.db");
        var guestDb = Path.Combine(tempRoot, "profiles", "guest", "mangareader.db");

        try
        {
            var legacyFactory = new SqliteConnectionFactory(legacyDb);
            await new SchemaInitializer(legacyFactory).InitializeAsync();

            var lib = new LibraryRepository(legacyFactory);
            var col = new Collection { Name = "Seinen" };
            var series = new Series { Title = "Berserk", CollectionId = col.Id };
            await lib.UpsertCollectionAsync(col);
            await lib.UpsertSeriesAsync(series);

            bool migrated = await DatabaseMigrationService.MigrateLegacyDatabaseToGuestIfNeededAsync(legacyDb, guestDb);

            Assert.True(migrated);
            Assert.True(File.Exists(legacyDb));
            Assert.True(File.Exists(guestDb));

            var guestLib = new LibraryRepository(new SqliteConnectionFactory(guestDb));
            Assert.Single(await guestLib.GetCollectionsAsync());
            Assert.Single(await guestLib.GetSeriesAsync());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public async Task ProfileConnectionAccessor_StrictlyIsolatesGuestAndAuthenticatedData()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"mangareader_iso_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        var guestDb = Path.Combine(tempRoot, "guest", "mangareader.db");
        var userDb = Path.Combine(tempRoot, "user_a", "mangareader.db");

        try
        {
            var accessor = new ProfileConnectionAccessor(guestDb);
            await new SchemaInitializer(accessor.CurrentFactory).InitializeAsync();
            var lib = new LibraryRepository(accessor);

            await lib.UpsertSeriesAsync(new Series { Title = "Serie de Invitado" });
            Assert.Single(await lib.GetSeriesAsync());

            // Cambiar a perfil autenticado: NO debe mezclar los datos de invitado.
            accessor.SwitchDatabase(userDb);
            await new SchemaInitializer(accessor.CurrentFactory).InitializeAsync();
            Assert.Empty(await lib.GetSeriesAsync());

            await lib.UpsertSeriesAsync(new Series { Title = "Serie de Usuario" });
            Assert.Single(await lib.GetSeriesAsync());

            // Volver a invitado: conserva únicamente sus propios datos.
            accessor.SwitchDatabase(guestDb);
            var guestSeries = await lib.GetSeriesAsync();
            Assert.Single(guestSeries);
            Assert.Equal("Serie de Invitado", guestSeries[0].Title);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public async Task ReadingStats_DerivesCollectionTimeWithoutDoubleCounting_AndRecoversInterruptedSessions()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"mangareader_stats_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        var dbPath = Path.Combine(tempRoot, "stats.db");

        try
        {
            var factory = new SqliteConnectionFactory(dbPath);
            await new SchemaInitializer(factory).InitializeAsync();

            var lib = new LibraryRepository(factory);
            var stats = new ReadingStatsRepository(factory);

            var col = new Collection { Name = "Favoritos" };
            var series = new Series { Title = "Chainsaw Man", CollectionId = col.Id };
            var vol = new Volume
            {
                SeriesId = series.Id,
                Title = "Tomo 1",
                VolumeLabel = "Tomo 1",
                DisplayOrder = 1,
                FilePath = Path.Combine(tempRoot, "csm1.cbz"),
                FileHash = "hash1",
                Format = DocumentFormat.Cbz,
                PageCount = 100
            };

            await lib.UpsertCollectionAsync(col);
            await lib.UpsertSeriesAsync(series);
            await lib.UpsertVolumeAsync(vol);

            // Sesión 1: 45 minutos (2700 s) cerrada normalmente.
            var s1 = new ReadingSession
            {
                VolumeId = vol.Id,
                StartedAtUtc = DateTimeOffset.UtcNow.AddHours(-2),
                LastHeartbeatUtc = DateTimeOffset.UtcNow.AddHours(-2),
                ActiveSeconds = 2700
            };
            await stats.StartSessionAsync(s1);
            await stats.EndSessionAsync(s1.Id, 2700, DateTimeOffset.UtcNow.AddHours(-1), ReadingSessionEndReason.Closed);

            // Sesión 2: quedó abierta simulando cierre inesperado con 600 s.
            var s2 = new ReadingSession
            {
                VolumeId = vol.Id,
                StartedAtUtc = DateTimeOffset.UtcNow.AddMinutes(-20),
                LastHeartbeatUtc = DateTimeOffset.UtcNow.AddMinutes(-10),
                ActiveSeconds = 600
            };
            await stats.StartSessionAsync(s2);

            int recovered = await stats.RecoverInterruptedSessionsAsync();
            Assert.Equal(1, recovered);

            var summary = await stats.GetStatsSummaryAsync();
            Assert.Equal(3300, summary.TotalActiveSeconds);
            Assert.Equal(3300, summary.BySeries.Single().TotalSeconds);
            Assert.Equal(3300, summary.ByCollection.Single().TotalSeconds);
            Assert.Equal(ReadingSessionEndReason.AppCrashRecovered, summary.RecentHistory.First().EndReason);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void AuthConfigLoader_RejectsPlaceholderClientId()
    {
        var settings = new AuthProviderSettings
        {
            ClientId = "TU_CLIENT_ID_AQUI",
            AuthorizeEndpoint = "about:blank",
            TokenEndpoint = "about:blank"
        };

        var result = AuthConfigLoader.ValidateProvider("Microsoft", settings, requireGuidClientId: true, "auth.config.json");
        Assert.False(result.IsValid);
        Assert.NotNull(result.ErrorMessage);
    }
}
