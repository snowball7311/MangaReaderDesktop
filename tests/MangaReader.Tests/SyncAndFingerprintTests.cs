using MangaReader.Auth.Sync;
using MangaReader.Documents.Import;
using Xunit;

namespace MangaReader.Tests;

public sealed class SyncAndFingerprintTests
{
    [Fact]
    public void ComputeSimilarityRatio_IgnoresZeroDHash_PreventsSolidColorFalsePositive()
    {
        var a = new List<string> { "0000000000000000", "0000000000000000" };
        var b = new List<string> { "0000000000000000", "0000000000000000" };

        double ratio = ContentFingerprint.ComputeSimilarityRatio(a, b);
        Assert.Equal(0.0, ratio);
    }

    [Fact]
    public void SyncMerge_CombinesAllSessionsIndefinitely_AndKeepsHigherActiveSeconds()
    {
        var now = DateTimeOffset.UtcNow;
        var sharedId = Guid.NewGuid().ToString("D").ToLowerInvariant();
        var winOnlyId = Guid.NewGuid().ToString("D").ToLowerInvariant();
        var iosOnlyId = Guid.NewGuid().ToString("D").ToLowerInvariant();

        var local = new SyncPayloadV1
        {
            DeviceId = "win-1",
            Sessions =
            [
                new SyncReadingSessionDto { Id = sharedId, VolumeId = "v1", FileHash = "h1", StartedAtUtc = now.AddDays(-60), LastHeartbeatUtc = now.AddDays(-60), ActiveSeconds = 300 },
                new SyncReadingSessionDto { Id = winOnlyId, VolumeId = "v1", FileHash = "h1", StartedAtUtc = now.AddDays(-100), LastHeartbeatUtc = now.AddDays(-100), ActiveSeconds = 900 }
            ]
        };

        var remote = new SyncPayloadV1
        {
            DeviceId = "ios-1",
            Sessions =
            [
                new SyncReadingSessionDto { Id = sharedId, VolumeId = "v1", FileHash = "h1", StartedAtUtc = now.AddDays(-60), LastHeartbeatUtc = now.AddDays(-60), ActiveSeconds = 480 },
                new SyncReadingSessionDto { Id = iosOnlyId, VolumeId = "v2", FileHash = "h2", StartedAtUtc = now.AddDays(-5), LastHeartbeatUtc = now.AddDays(-5), ActiveSeconds = 600 }
            ]
        };

        var merged = SyncContractMapper.Merge(local, remote, "win-1");

        Assert.Equal(3, merged.Sessions.Count);
        Assert.Equal(480, merged.Sessions.Single(s => s.Id == sharedId).ActiveSeconds);
        Assert.Equal(900, merged.Sessions.Single(s => s.Id == winOnlyId).ActiveSeconds);
        Assert.Equal(600, merged.Sessions.Single(s => s.Id == iosOnlyId).ActiveSeconds);
    }

    [Fact]
    public void SyncMerge_StarredPages_UsesLastWriteWinsAndPreservesSoftDelete()
    {
        var t1 = new DateTimeOffset(2026, 12, 29, 10, 0, 0, TimeSpan.Zero);
        var t2 = t1.AddMinutes(5);

        var local = new SyncPayloadV1
        {
            DeviceId = "win-1",
            StarredPages =
            [
                new SyncStarredPageDto
                {
                    Id = "sp-1",
                    VolumeId = "v1",
                    FileHash = "abc123",
                    ContentHash = "ch-1",
                    SeriesTitle = "A Silent Voice",
                    VolumeLabel = "Tomo 3",
                    PageIndex = 12,
                    CreatedAtUtc = t1,
                    UpdatedAtUtc = t1
                }
            ]
        };

        var remote = new SyncPayloadV1
        {
            DeviceId = "ios-1",
            StarredPages =
            [
                new SyncStarredPageDto
                {
                    Id = "sp-1-remote",
                    VolumeId = "v1-ios",
                    FileHash = "abc123",
                    ContentHash = "ch-1",
                    SeriesTitle = "A Silent Voice",
                    VolumeLabel = "Tomo 3",
                    PageIndex = 12,
                    CreatedAtUtc = t1,
                    UpdatedAtUtc = t2,
                    DeletedAtUtc = t2
                },
                new SyncStarredPageDto
                {
                    Id = "sp-2",
                    VolumeId = "v2",
                    FileHash = "def456",
                    SeriesTitle = "The Promised Neverland",
                    VolumeLabel = "Tomo 1",
                    PageIndex = 4,
                    CreatedAtUtc = t2,
                    UpdatedAtUtc = t2
                }
            ]
        };

        var merged = SyncContractMapper.Merge(local, remote, "win-1");

        Assert.Equal(2, merged.StarredPages.Count);
        var softDeleted = merged.StarredPages.Single(s => s.ContentHash == "ch-1" && s.PageIndex == 12);
        Assert.NotNull(softDeleted.DeletedAtUtc);
        Assert.Contains(merged.StarredPages, s => s.FileHash == "def456" && s.PageIndex == 4 && s.DeletedAtUtc is null);
    }
}
