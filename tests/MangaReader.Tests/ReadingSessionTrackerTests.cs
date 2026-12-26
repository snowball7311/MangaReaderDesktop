using MangaReader.Core.Enums;
using MangaReader.Core.Tracking;
using Xunit;

namespace MangaReader.Tests;

public sealed class ReadingSessionTrackerTests
{
    [Fact]
    public void OpeningVolume_DoesNotStartActiveReading()
    {
        var volumeId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        var result = ReadingSessionTracker.RecordOpened(volumeId, 100, null, "pc-1", now);

        Assert.False(result.Progress.IsStarted);
        Assert.Null(result.Progress.LastReadAtUtc);
        Assert.False(result.BecameActiveNow);
        Assert.Contains(result.Events, e => e.EventType == ReadingEventType.Opened);
    }

    [Fact]
    public void ViewingFirstPage_DoesNotMarkVolumeAsStarted()
    {
        var volumeId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        var result = ReadingSessionTracker.RecordPageViewed(volumeId, pageIndex: 0, totalPages: 100, null, "pc-1", now);

        Assert.False(result.Progress.IsStarted);
        Assert.Null(result.Progress.LastReadAtUtc);
        Assert.False(result.BecameActiveNow);
        Assert.Equal(1, result.Progress.CompletionPercent);
    }

    [Fact]
    public void ViewingSecondPage_StartsActiveReadingAndUpdatesTimestamp()
    {
        var volumeId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        var result = ReadingSessionTracker.RecordPageViewed(volumeId, pageIndex: 1, totalPages: 100, null, "pc-1", now);

        Assert.True(result.Progress.IsStarted);
        Assert.True(result.BecameActiveNow);
        Assert.Equal(now, result.Progress.FirstValidReadAtUtc);
        Assert.Equal(now, result.Progress.LastReadAtUtc);
        Assert.Equal(2, result.Progress.CompletionPercent);
        Assert.Contains(result.Events, e => e.EventType == ReadingEventType.ValidReadStarted);
    }

    [Fact]
    public void ViewingLastPage_TriggersCompletedEvent()
    {
        var volumeId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        var result = ReadingSessionTracker.RecordPageViewed(volumeId, pageIndex: 49, totalPages: 50, null, "pc-1", now);

        Assert.True(result.ReachedEndNow);
        Assert.Equal(100, result.Progress.CompletionPercent);
        Assert.Contains(result.Events, e => e.EventType == ReadingEventType.Completed);
    }
}
