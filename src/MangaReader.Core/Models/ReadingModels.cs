using MangaReader.Core.Enums;
using MangaReader.Core.Sync;

namespace MangaReader.Core.Models;

public sealed class ReadingProgress : ISyncableEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid VolumeId { get; set; }
    public int LastPageIndex { get; set; }
    public int HighestPageReached { get; set; }
    public int TotalPages { get; set; }
    public double CompletionPercent { get; set; }

    /// <summary>Solo pasa a true cuando el usuario visualiza al menos la segunda página (índice >= 1).</summary>
    public bool IsStarted { get; set; }

    public DateTimeOffset? FirstValidReadAtUtc { get; set; }
    public DateTimeOffset? LastReadAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DeletedAtUtc { get; set; }
    public string LastModifiedByDeviceId { get; set; } = string.Empty;
    public long SyncVersion { get; set; }
}

public sealed class ReadingEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid VolumeId { get; set; }
    public ReadingEventType EventType { get; set; }
    public int PageIndex { get; set; }
    public DateTimeOffset OccurredAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public string DeviceId { get; set; } = string.Empty;
}

public sealed record ActiveReadingCardItem(
    Guid VolumeId,
    string SeriesTitle,
    string VolumeLabel,
    string? CoverPath,
    int CompletionPercent,
    DateTimeOffset LastReadAtUtc);
