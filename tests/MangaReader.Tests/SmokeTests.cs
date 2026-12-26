using MangaReader.Core.Enums;
using MangaReader.Core.Models;
using MangaReader.Data.Database;
using MangaReader.Documents.Readers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace MangaReader.Tests;

public sealed class SmokeTests
{
    [Fact]
    public async Task SchemaInitializer_CreatesDatabaseInWalMode()
    {
        var tempDb = Path.Combine(Path.GetTempPath(), $"mangareader_test_{Guid.NewGuid():N}.db");
        try
        {
            var factory = new SqliteConnectionFactory(tempDb);
            var initializer = new SchemaInitializer(factory);

            await initializer.InitializeAsync();

            string? tableName;
            string? journalMode;
            await using (var conn = await factory.OpenConnectionAsync())
            {
                await using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name='ReadingProgress';";
                    tableName = await cmd.ExecuteScalarAsync() as string;
                }

                await using (var pragma = conn.CreateCommand())
                {
                    pragma.CommandText = "PRAGMA journal_mode;";
                    journalMode = await pragma.ExecuteScalarAsync() as string;
                }
            }

            Assert.Equal("ReadingProgress", tableName);
            Assert.Equal("wal", journalMode, ignoreCase: true);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(tempDb)) File.Delete(tempDb);
            var wal = tempDb + "-wal";
            var shm = tempDb + "-shm";
            if (File.Exists(wal)) File.Delete(wal);
            if (File.Exists(shm)) File.Delete(shm);
        }
    }

    [Fact]
    public async Task DocumentReaderFactory_DetectsPdfByMagicBytes()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"mangareader_pdf_{Guid.NewGuid():N}.bin");
        try
        {
            await File.WriteAllBytesAsync(tempFile, "%PDF-1.7\n"u8.ToArray());
            var factory = new DocumentReaderFactory();

            var format = await factory.DetectFormatAsync(tempFile);

            Assert.Equal(DocumentFormat.Pdf, format);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }

    [Fact]
    public void Volume_DefaultsToValidLocalState()
    {
        var volume = new Volume { Title = "Tomo 1", DisplayOrder = 1 };

        Assert.NotEqual(Guid.Empty, volume.Id);
        Assert.False(volume.IsMissing);
        Assert.False(volume.NeedsOrderReview);
    }
}
