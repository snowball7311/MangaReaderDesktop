using MangaReader.Core.Enums;
using MangaReader.Core.Models;

namespace MangaReader.Core.Tracking;

public sealed record TrackingUpdateResult(
    ReadingProgress Progress,
    IReadOnlyList<ReadingEvent> Events,
    bool BecameActiveNow,
    bool ReachedEndNow);

public static class ReadingSessionTracker
{
    public const int MinimumPageIndexForValidRead = 1; // Segunda página (índice 0-based)
    public const int MaxActiveReadings = 5;

    public static TrackingUpdateResult RecordOpened(
        Guid volumeId,
        int totalPages,
        ReadingProgress? existingProgress,
        string deviceId,
        DateTimeOffset nowUtc)
    {
        var progress = CloneOrCreate(volumeId, totalPages, existingProgress, deviceId, nowUtc);
        var events = new List<ReadingEvent>
        {
            new()
            {
                VolumeId = volumeId,
                EventType = ReadingEventType.Opened,
                PageIndex = progress.LastPageIndex,
                OccurredAtUtc = nowUtc,
                DeviceId = deviceId
            }
        };

        return new TrackingUpdateResult(progress, events, BecameActiveNow: false, ReachedEndNow: false);
    }

    public static TrackingUpdateResult RecordPageViewed(
        Guid volumeId,
        int pageIndex,
        int totalPages,
        ReadingProgress? existingProgress,
        string deviceId,
        DateTimeOffset nowUtc)
    {
        int safeTotal = Math.Max(0, totalPages);
        int clampedPage = safeTotal == 0 ? 0 : Math.Clamp(pageIndex, 0, safeTotal - 1);

        var progress = CloneOrCreate(volumeId, safeTotal, existingProgress, deviceId, nowUtc);
        var events = new List<ReadingEvent>();
        bool becameActiveNow = false;
        bool reachedEndNow = false;

        progress.TotalPages = safeTotal;
        progress.LastPageIndex = clampedPage;
        if (clampedPage > progress.HighestPageReached)
        {
            progress.HighestPageReached = clampedPage;
        }

        progress.CompletionPercent = CalculatePercent(clampedPage, safeTotal);
        progress.UpdatedAtUtc = nowUtc;
        progress.LastModifiedByDeviceId = deviceId;
        progress.SyncVersion++;

        // Solo al visualizar la segunda página (índice >= 1) se inicia una lectura válida.
        if (clampedPage >= MinimumPageIndexForValidRead)
        {
            if (!progress.IsStarted)
            {
                progress.IsStarted = true;
                progress.FirstValidReadAtUtc ??= nowUtc;
                becameActiveNow = true;

                events.Add(new ReadingEvent
                {
                    VolumeId = volumeId,
                    EventType = ReadingEventType.ValidReadStarted,
                    PageIndex = clampedPage,
                    OccurredAtUtc = nowUtc,
                    DeviceId = deviceId
                });
            }

            progress.LastReadAtUtc = nowUtc;
        }

        events.Add(new ReadingEvent
        {
            VolumeId = volumeId,
            EventType = ReadingEventType.PageChanged,
            PageIndex = clampedPage,
            OccurredAtUtc = nowUtc,
            DeviceId = deviceId
        });

        if (safeTotal > 0 && clampedPage == safeTotal - 1)
        {
            reachedEndNow = true;
            events.Add(new ReadingEvent
            {
                VolumeId = volumeId,
                EventType = ReadingEventType.Completed,
                PageIndex = clampedPage,
                OccurredAtUtc = nowUtc,
                DeviceId = deviceId
            });
        }

        return new TrackingUpdateResult(progress, events, becameActiveNow, reachedEndNow);
    }

    public static double CalculatePercent(int lastPageIndex, int totalPages)
    {
        if (totalPages <= 0)
        {
            return 0;
        }

        double raw = ((lastPageIndex + 1d) / totalPages) * 100d;
        return Math.Round(Math.Clamp(raw, 0d, 100d), 2);
    }

    private static ReadingProgress CloneOrCreate(
        Guid volumeId,
        int totalPages,
        ReadingProgress? existing,
        string deviceId,
        DateTimeOffset nowUtc)
    {
        if (existing is null)
        {
            return new ReadingProgress
            {
                VolumeId = volumeId,
                TotalPages = totalPages,
                UpdatedAtUtc = nowUtc,
                LastModifiedByDeviceId = deviceId
            };
        }

        return new ReadingProgress
        {
            Id = existing.Id,
            VolumeId = existing.VolumeId,
            LastPageIndex = existing.LastPageIndex,
            HighestPageReached = existing.HighestPageReached,
            TotalPages = totalPages > 0 ? totalPages : existing.TotalPages,
            CompletionPercent = existing.CompletionPercent,
            IsStarted = existing.IsStarted,
            FirstValidReadAtUtc = existing.FirstValidReadAtUtc,
            LastReadAtUtc = existing.LastReadAtUtc,
            UpdatedAtUtc = existing.UpdatedAtUtc,
            DeletedAtUtc = existing.DeletedAtUtc,
            LastModifiedByDeviceId = existing.LastModifiedByDeviceId,
            SyncVersion = existing.SyncVersion
        };
    }
}
