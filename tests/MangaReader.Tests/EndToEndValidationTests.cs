using System.IO.Compression;
using MangaReader.Core.Abstractions;
using MangaReader.Core.Enums;
using MangaReader.Core.Models;
using MangaReader.Core.Tracking;
using MangaReader.Data.Database;
using MangaReader.Data.Repositories;
using MangaReader.Documents.Import;
using MangaReader.Documents.Readers;
using Microsoft.Data.Sqlite;
using SkiaSharp;
using Xunit;

namespace MangaReader.Tests;

public sealed class EndToEndValidationTests
{
    [Fact]
    public async Task FolderImport_OrdersNumerically_FlagsAmbiguous_AndSupportsManualCopy()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"mangareader_e2e_{Guid.NewGuid():N}");
        var sourceFolder = Path.Combine(tempRoot, "source");
        Directory.CreateDirectory(sourceFolder);

        try
        {
            var appPaths = new TestAppPaths(Path.Combine(tempRoot, "appdata"));
            var factory = new SqliteConnectionFactory(appPaths.DatabasePath);
            await new SchemaInitializer(factory).InitializeAsync();

            var libraryRepo = new LibraryRepository(factory);
            var importService = new LibraryImportService(libraryRepo, new DocumentReaderFactory(), appPaths);

            CreateSampleCbz(Path.Combine(sourceFolder, "OneTest - Tomo 10.cbz"), 2, 10);
            CreateSampleCbz(Path.Combine(sourceFolder, "OneTest - Tomo 2.cbz"), 2, 2);
            CreateSampleCbz(Path.Combine(sourceFolder, "OneTest - Tomo 1.cbz"), 2, 1);
            CreateSampleCbz(Path.Combine(sourceFolder, "Historia suelta sin numero.cbz"), 2, 99);

            var collection = new Collection { Name = "Favoritos" };
            await libraryRepo.UpsertCollectionAsync(collection);

            var summary = await importService.ImportFolderAsync(sourceFolder, includeSubfolders: true, targetCollectionId: collection.Id);
            Assert.Equal(4, summary.ImportedCount);
            Assert.Equal(1, summary.ReviewNeededCount);

            var series = (await libraryRepo.GetSeriesAsync(collection.Id))
                .Single(s => s.Title == "OneTest");
            var ordered = await libraryRepo.GetVolumesBySeriesAsync(series.Id);

            Assert.Equal(["Tomo 1", "Tomo 2", "Tomo 10"], ordered.Select(v => v.VolumeLabel).ToArray());

            // La copia manual a la biblioteca administrada no borra el archivo original
            string originalPath = ordered[0].FilePath;
            string copiedPath = await importService.CopyToManagedLibraryAsync(ordered[0].Id);
            Assert.True(File.Exists(originalPath));
            Assert.True(File.Exists(copiedPath));
            Assert.StartsWith(appPaths.DefaultManagedLibraryDirectory, copiedPath, StringComparison.OrdinalIgnoreCase);

            // Reimportar la carpeta omite duplicados por SHA-256 / ruta
            var secondSummary = await importService.ImportFolderAsync(sourceFolder);
            Assert.Equal(0, secondSummary.ImportedCount);
            Assert.Equal(4, secondSummary.DuplicateCount);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public async Task PreferencesAndProgress_PersistAcrossFreshConnection()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"mangareader_restart_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        var dbPath = Path.Combine(tempRoot, "restart.db");

        try
        {
            // Sesión 1
            var factory1 = new SqliteConnectionFactory(dbPath);
            await new SchemaInitializer(factory1).InitializeAsync();

            var prefs1 = new PreferencesRepository(factory1);
            await prefs1.SetAsync("ui.theme", "Light", PreferenceScope.DeviceLocal);
            await prefs1.SetAsync("reader.warm.level", "55", PreferenceScope.Global);

            var lib1 = new LibraryRepository(factory1);
            var prog1 = new ProgressRepository(factory1);
            var series = new Series { Title = "Persistencia" };
            await lib1.UpsertSeriesAsync(series);

            var vol = new Volume
            {
                SeriesId = series.Id,
                Title = "Tomo 1",
                VolumeLabel = "Tomo 1",
                DisplayOrder = 1,
                FilePath = Path.Combine(tempRoot, "fake.cbz"),
                FileHash = "abc123",
                Format = DocumentFormat.Cbz,
                PageCount = 40
            };
            await lib1.UpsertVolumeAsync(vol);

            var update = ReadingSessionTracker.RecordPageViewed(vol.Id, 19, 40, null, "pc-1", DateTimeOffset.UtcNow);
            await prog1.SaveProgressAndEventsAsync(update.Progress, update.Events);

            SqliteConnection.ClearAllPools();

            // Sesión 2 (simula reapertura tras cierre inesperado)
            var factory2 = new SqliteConnectionFactory(dbPath);
            var prefs2 = new PreferencesRepository(factory2);
            var prog2 = new ProgressRepository(factory2);

            Assert.Equal("Light", await prefs2.GetAsync("ui.theme"));
            Assert.Equal("55", await prefs2.GetAsync("reader.warm.level"));

            var saved = await prog2.GetProgressAsync(vol.Id);
            Assert.NotNull(saved);
            Assert.Equal(19, saved.LastPageIndex);
            Assert.Equal(50, saved.CompletionPercent);
            Assert.True(saved.IsStarted);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, recursive: true);
        }
    }

    private static void CreateSampleCbz(string outputPath, int pageCount, byte colorSeed)
    {
        using var zip = ZipFile.Open(outputPath, ZipArchiveMode.Create);
        for (int i = 1; i <= pageCount; i++)
        {
            var entry = zip.CreateEntry($"page_{i}.png");
            using var entryStream = entry.Open();
            using var bitmap = new SKBitmap(160, 240);
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(new SKColor(colorSeed, (byte)(50 * i), 180));
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Png, 90);
            data.SaveTo(entryStream);
        }
    }

    private sealed class TestAppPaths : IAppPaths
    {
        public TestAppPaths(string root)
        {
            AppDataRoot = root;
            DatabasePath = Path.Combine(root, "test.db");
            CoversDirectory = Path.Combine(root, "Covers");
            ThumbnailsDirectory = Path.Combine(root, "Thumbnails");
            DefaultManagedLibraryDirectory = Path.Combine(root, "Library");
        }

        public string AppDataRoot { get; }
        public string DatabasePath { get; }
        public string CoversDirectory { get; }
        public string ThumbnailsDirectory { get; }
        public string DefaultManagedLibraryDirectory { get; }
    }
}
