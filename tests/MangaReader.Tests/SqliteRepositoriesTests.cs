using MangaReader.Core.Enums;
using MangaReader.Core.Models;
using MangaReader.Core.Tracking;
using MangaReader.Data.Database;
using MangaReader.Data.Repositories;
using Microsoft.Data.Sqlite;
using Xunit;

namespace MangaReader.Tests;

public sealed class SqliteRepositoriesTests
{
    [Fact]
    public async Task ProgressRepository_KeepsOnlyTopFiveActiveAndPreservesIndependentProgress()
    {
        var tempDb = Path.Combine(Path.GetTempPath(), $"mangareader_repo_{Guid.NewGuid():N}.db");
        try
        {
            var factory = new SqliteConnectionFactory(tempDb);
            await new SchemaInitializer(factory).InitializeAsync();

            var libraryRepo = new LibraryRepository(factory);
            var progressRepo = new ProgressRepository(factory);

            var series = new Series { Title = "Serie Demo" };
            await libraryRepo.UpsertSeriesAsync(series);

            var baseTime = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
            var volumes = new List<Volume>();

            for (int i = 1; i <= 6; i++)
            {
                var vol = new Volume
                {
                    SeriesId = series.Id,
                    Title = $"Serie Demo - Tomo {i}",
                    VolumeLabel = $"Tomo {i}",
                    DisplayOrder = i,
                    FilePath = $@"C:\Temp\vol_{i}.cbz",
                    FileHash = $"hash_{i}",
                    Format = DocumentFormat.Cbz,
                    PageCount = 100
                };
                volumes.Add(vol);
                await libraryRepo.UpsertVolumeAsync(vol);
            }

            // Tomo 1 leído al 90 % hace tiempo (saldrá del Top 5 pero conserva su 90 %)
            var v1Result = ReadingSessionTracker.RecordPageViewed(volumes[0].Id, 89, 100, null, "pc-1", baseTime);
            await progressRepo.SaveProgressAndEventsAsync(v1Result.Progress, v1Result.Events);

            // Tomos 2..6 leídos más recientemente con 10 %
            for (int i = 1; i < 6; i++)
            {
                var res = ReadingSessionTracker.RecordPageViewed(volumes[i].Id, 9, 100, null, "pc-1", baseTime.AddDays(i));
                await progressRepo.SaveProgressAndEventsAsync(res.Progress, res.Events);
            }

            var topActive = await progressRepo.GetTopActiveReadingsAsync(5);

            Assert.Equal(5, topActive.Count);
            Assert.Equal("Tomo 6", topActive[0].VolumeLabel);
            Assert.Equal("Tomo 2", topActive[4].VolumeLabel);
            Assert.DoesNotContain(topActive, x => x.VolumeLabel == "Tomo 1");

            var vol1Saved = await progressRepo.GetProgressAsync(volumes[0].Id);
            Assert.NotNull(vol1Saved);
            Assert.Equal(90, vol1Saved.CompletionPercent);
            Assert.True(vol1Saved.IsStarted);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            DeleteTempDb(tempDb);
        }
    }

    [Fact]
    public async Task LibraryRepository_OrdersNumericallyAndResolvesNextVolumeAndRelocation()
    {
        var tempDb = Path.Combine(Path.GetTempPath(), $"mangareader_lib_{Guid.NewGuid():N}.db");
        try
        {
            var factory = new SqliteConnectionFactory(tempDb);
            await new SchemaInitializer(factory).InitializeAsync();

            var repo = new LibraryRepository(factory);
            var series = new Series { Title = "Naruto" };
            await repo.UpsertSeriesAsync(series);

            var v10 = new Volume { SeriesId = series.Id, Title = "Tomo 10", VolumeLabel = "Tomo 10", DisplayOrder = 10, FilePath = @"C:\A\10.cbz", FileHash = "h10", Format = DocumentFormat.Cbz, PageCount = 180 };
            var v2 = new Volume { SeriesId = series.Id, Title = "Tomo 2", VolumeLabel = "Tomo 2", DisplayOrder = 2, FilePath = @"C:\A\2.cbz", FileHash = "h2", Format = DocumentFormat.Cbz, PageCount = 180 };
            await repo.UpsertVolumeAsync(v10);
            await repo.UpsertVolumeAsync(v2);

            var next = await repo.GetNextVolumeInSeriesAsync(v2.Id);
            Assert.NotNull(next);
            Assert.Equal(v10.Id, next.Id);

            await repo.MarkVolumeMissingAsync(v2.Id, true);
            Assert.True((await repo.GetVolumeByIdAsync(v2.Id))!.IsMissing);

            await repo.UpdateVolumePathAsync(v2.Id, @"D:\Moved\2.cbz");
            var relocated = await repo.GetVolumeByIdAsync(v2.Id);
            Assert.False(relocated!.IsMissing);
            Assert.Equal(@"D:\Moved\2.cbz", relocated.FilePath);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            DeleteTempDb(tempDb);
        }
    }

    private static void DeleteTempDb(string dbPath)
    {
        if (File.Exists(dbPath)) File.Delete(dbPath);
        if (File.Exists(dbPath + "-wal")) File.Delete(dbPath + "-wal");
        if (File.Exists(dbPath + "-shm")) File.Delete(dbPath + "-shm");
    }
}
