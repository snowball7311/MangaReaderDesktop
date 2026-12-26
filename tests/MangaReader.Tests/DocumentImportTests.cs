using System.IO.Compression;
using MangaReader.Core.Abstractions;
using MangaReader.Core.Enums;
using MangaReader.Data.Database;
using MangaReader.Data.Repositories;
using MangaReader.Documents.Import;
using MangaReader.Documents.Readers;
using Microsoft.Data.Sqlite;
using SkiaSharp;
using Xunit;

namespace MangaReader.Tests;

public sealed class DocumentImportTests
{
    [Fact]
    public async Task ImportService_ImportsCbz_ExtractsCoverAndDetectsDuplicates()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"mangareader_import_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            var appPaths = new TestAppPaths(Path.Combine(tempRoot, "appdata"));
            var factory = new SqliteConnectionFactory(appPaths.DatabasePath);
            await new SchemaInitializer(factory).InitializeAsync();

            var libraryRepo = new LibraryRepository(factory);
            var readerFactory = new DocumentReaderFactory();
            var importService = new LibraryImportService(libraryRepo, readerFactory, appPaths);

            string cbzPath = Path.Combine(tempRoot, "TestManga - Tomo 01.cbz");
            CreateSampleCbz(cbzPath, 3);
            long originalSize = new FileInfo(cbzPath).Length;

            var firstRun = await importService.ImportFilesAsync([cbzPath]);
            Assert.Equal(1, firstRun.ImportedCount);
            Assert.Equal(0, firstRun.DuplicateCount);

            var importedVol = firstRun.Items[0].Volume!;
            Assert.Equal(DocumentFormat.Cbz, importedVol.Format);
            Assert.Equal(3, importedVol.PageCount);
            Assert.Equal(1, importedVol.DisplayOrder);
            Assert.Equal("Tomo 1", importedVol.VolumeLabel);
            Assert.NotNull(importedVol.CoverPath);
            Assert.True(File.Exists(importedVol.CoverPath));
            Assert.NotNull(importedVol.ThumbnailPath);
            Assert.True(File.Exists(importedVol.ThumbnailPath));

            // El archivo original nunca debe modificarse
            Assert.Equal(originalSize, new FileInfo(cbzPath).Length);
            Assert.Equal(cbzPath, importedVol.FilePath);

            // Reimportar la misma ruta debe detectarse como duplicado
            var secondRun = await importService.ImportFilesAsync([cbzPath]);
            Assert.Equal(0, secondRun.ImportedCount);
            Assert.Equal(1, secondRun.DuplicateCount);
            Assert.Equal(ImportItemStatus.SkippedDuplicatePath, secondRun.Items[0].Status);

            // Copiar el archivo con otro nombre debe detectarse como duplicado por SHA-256
            string copyPath = Path.Combine(tempRoot, "TestManga - Tomo 01 copia.cbz");
            File.Copy(cbzPath, copyPath);
            var thirdRun = await importService.ImportFilesAsync([copyPath]);
            Assert.Equal(0, thirdRun.ImportedCount);
            Assert.Equal(ImportItemStatus.SkippedDuplicateHash, thirdRun.Items[0].Status);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    private static void CreateSampleCbz(string outputPath, int pageCount)
    {
        using var zip = ZipFile.Open(outputPath, ZipArchiveMode.Create);
        for (int i = 1; i <= pageCount; i++)
        {
            // Nombres sin ceros a la izquierda para validar orden natural (page_2 antes que page_10)
            var entry = zip.CreateEntry($"page_{i}.png");
            using var entryStream = entry.Open();
            using var bitmap = new SKBitmap(200, 300);
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(new SKColor((byte)(40 * i), 120, 200));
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
