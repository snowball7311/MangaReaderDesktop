using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using MangaReader.App.Services;
using MangaReader.Core.Abstractions;
using MangaReader.Core.Enums;
using MangaReader.Core.Models;

namespace MangaReader.App.ViewModels;

public enum StatsRangeMode
{
    Day = 0,
    Week = 1,
    All = 2
}

public sealed record StatBarBucket(string Label, double BarHeight, double BarOpacity, string Tooltip);

public sealed record StatVolumeAggregate(
    Guid VolumeId,
    string SeriesTitle,
    string VolumeLabel,
    string DurationText,
    double RelativePercent,
    long TotalSeconds,
    IReadOnlyList<ReadingHistoryItem> Sessions);

public sealed partial class StatsViewModel : ObservableObject
{
    private const AuthProviderType GoogleProvider = (AuthProviderType)2;
    private readonly IReadingStatsRepository _statsRepository;
    private readonly ProfileContext _profileContext;
    private readonly GoogleDriveSyncCoordinator _syncCoordinator;
    private List<ReadingHistoryItem> _allHistory = [];

    public ObservableCollection<StatBarBucket> ChartBars { get; } = [];
    public ObservableCollection<StatVolumeAggregate> VolumeStats { get; } = [];

    [ObservableProperty]
    public partial int SelectedRangeIndex { get; set; } = 1; // 0 = Día, 1 = Semana, 2 = Todo

    [ObservableProperty]
    public partial string ProfileHeaderText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string HeaderMetricLabel { get; set; } = "Promedio diario";

    [ObservableProperty]
    public partial string HeaderMetricValue { get; set; } = "0 min";

    [ObservableProperty]
    public partial string TotalTimeText { get; set; } = "0 min";

    [ObservableProperty]
    public partial string TotalSessionsText { get; set; } = "0 sesiones";

    [ObservableProperty]
    public partial bool IsEmpty { get; set; } = true;

    [ObservableProperty]
    public partial bool IsGoogleAuthenticated { get; set; }

    [ObservableProperty]
    public partial bool IsSyncing { get; set; }

    [ObservableProperty]
    public partial string SyncStatusText { get; set; } = string.Empty;

    public StatsViewModel(
        IReadingStatsRepository statsRepository,
        ProfileContext profileContext,
        GoogleDriveSyncCoordinator syncCoordinator)
    {
        _statsRepository = statsRepository;
        _profileContext = profileContext;
        _syncCoordinator = syncCoordinator;
    }

    partial void OnSelectedRangeIndexChanged(int value)
    {
        RebuildView();
    }

    public async Task SyncAndLoadAsync()
    {
        IsGoogleAuthenticated = _profileContext.ActiveProfile.Provider == GoogleProvider;
        if (!IsGoogleAuthenticated)
        {
            await LoadAsync();
            return;
        }

        IsSyncing = true;
        SyncStatusText = "Sincronizando con Google Drive...";
        try
        {
            var (_, msg) = await _syncCoordinator.SyncNowAsync();
            SyncStatusText = _syncCoordinator.LastSyncUtc is { } last
                ? $"{msg} ({last.ToLocalTime():HH:mm})"
                : msg;
        }
        finally
        {
            IsSyncing = false;
        }

        await LoadAsync();
    }

    public async Task LoadAsync()
    {
        var profile = _profileContext.ActiveProfile;
        ProfileHeaderText = $"Perfil activo: {profile.DisplayName} ({_profileContext.ProviderBadgeText})";
        IsGoogleAuthenticated = profile.Provider == GoogleProvider;
        if (IsGoogleAuthenticated && string.IsNullOrWhiteSpace(SyncStatusText))
        {
            SyncStatusText = _syncCoordinator.LastSyncUtc is { } last
                ? $"Última sincronización: {last.ToLocalTime():dd/MM/yyyy HH:mm}"
                : (_syncCoordinator.LastStatusMessage ?? "Listo para sincronizar con iOS.");
        }

        var summary = await _statsRepository.GetStatsSummaryAsync(500);
        _allHistory = summary.RecentHistory.Where(h => h.ActiveSeconds > 0).ToList();
        RebuildView();
    }

    private void RebuildView()
    {
        var mode = (StatsRangeMode)Math.Clamp(SelectedRangeIndex, 0, 2);
        var nowLocal = DateTime.Now;
        var todayStart = nowLocal.Date;

        var filtered = _allHistory.Where(h =>
        {
            var local = h.StartedAtUtc.ToLocalTime().DateTime;
            return mode switch
            {
                StatsRangeMode.Day => local.Date == todayStart,
                StatsRangeMode.Week => local.Date >= todayStart.AddDays(-6),
                _ => true
            };
        }).ToList();

        long totalSeconds = filtered.Sum(h => h.ActiveSeconds);
        TotalTimeText = FormatDuration(totalSeconds);
        TotalSessionsText = filtered.Count == 1 ? "1 sesión" : $"{filtered.Count} sesiones";
        IsEmpty = filtered.Count == 0;

        HeaderMetricLabel = mode switch
        {
            StatsRangeMode.Day => "Lectura de hoy",
            StatsRangeMode.Week => "Promedio diario",
            _ => "Tiempo total"
        };
        HeaderMetricValue = mode == StatsRangeMode.Week
            ? FormatDuration(totalSeconds / 7)
            : FormatDuration(totalSeconds);

        // Barras verticales redondeadas estilo Tiempo en pantalla
        ChartBars.Clear();
        const double maxBarPx = 128.0;

        if (mode == StatsRangeMode.Day)
        {
            var hours = new long[24];
            foreach (var h in filtered)
            {
                int hr = h.StartedAtUtc.ToLocalTime().Hour;
                if (hr is >= 0 and < 24) hours[hr] += h.ActiveSeconds;
            }
            long maxVal = Math.Max(hours.Max(), 60L);
            for (int i = 0; i < 24; i++)
            {
                double height = hours[i] > 0 ? Math.Max(6, (double)hours[i] / maxVal * maxBarPx) : 3;
                string lbl = i % 6 == 0 ? $"{i}" : "";
                ChartBars.Add(new StatBarBucket(lbl, height, hours[i] > 0 ? 1.0 : 0.2, $"{i:00}:00 — {FormatDuration(hours[i])}"));
            }
        }
        else if (mode == StatsRangeMode.Week)
        {
            string[] dayLetters = ["D", "L", "M", "M", "J", "V", "S"];
            var days = new (DateTime Date, long Secs)[7];
            for (int i = 0; i < 7; i++)
            {
                days[i] = (todayStart.AddDays(-6 + i), 0);
            }
            foreach (var h in filtered)
            {
                var d = h.StartedAtUtc.ToLocalTime().Date;
                for (int i = 0; i < 7; i++)
                {
                    if (days[i].Date == d) days[i].Secs += h.ActiveSeconds;
                }
            }
            long maxVal = Math.Max(days.Max(x => x.Secs), 60L);
            foreach (var d in days)
            {
                double height = d.Secs > 0 ? Math.Max(6, (double)d.Secs / maxVal * maxBarPx) : 3;
                string lbl = dayLetters[(int)d.Date.DayOfWeek];
                ChartBars.Add(new StatBarBucket(lbl, height, d.Secs > 0 ? 1.0 : 0.2, $"{d.Date:dd/MM} — {FormatDuration(d.Secs)}"));
            }
        }
        else
        {
            var grouped = filtered
                .GroupBy(h => h.StartedAtUtc.ToLocalTime().Date)
                .OrderBy(g => g.Key)
                .TakeLast(7)
                .ToList();
            if (grouped.Count == 0)
            {
                for (int i = 0; i < 7; i++)
                    ChartBars.Add(new StatBarBucket("-", 3, 0.2, "Sin datos"));
            }
            else
            {
                long maxVal = Math.Max(grouped.Max(g => g.Sum(x => x.ActiveSeconds)), 60L);
                foreach (var g in grouped)
                {
                    long secs = g.Sum(x => x.ActiveSeconds);
                    double height = Math.Max(6, (double)secs / maxVal * maxBarPx);
                    ChartBars.Add(new StatBarBucket(g.Key.ToString("d/M"), height, 1.0, $"{g.Key:dd/MM/yyyy} — {FormatDuration(secs)}"));
                }
            }
        }

        // Agrupado por tomo (una sola fila por tomo en vez de lista eterna de sesiones)
        VolumeStats.Clear();
        var byVolume = filtered
            .GroupBy(h => h.VolumeId)
            .Select(g =>
            {
                var first = g.First();
                long secs = g.Sum(x => x.ActiveSeconds);
                return (first, secs, sessions: g.OrderByDescending(x => x.StartedAtUtc).ToList());
            })
            .OrderByDescending(x => x.secs)
            .ToList();

        long topSecs = byVolume.Count > 0 ? Math.Max(byVolume[0].secs, 1) : 1;
        foreach (var item in byVolume)
        {
            double pct = Math.Clamp((double)item.secs / topSecs * 100.0, 2, 100);
            VolumeStats.Add(new StatVolumeAggregate(
                item.first.VolumeId,
                item.first.SeriesTitle,
                item.first.VolumeLabel,
                FormatDuration(item.secs),
                pct,
                item.secs,
                item.sessions));
        }
    }

    public static string FormatDuration(long totalSeconds)
    {
        if (totalSeconds <= 0) return "0 seg.";
        var ts = TimeSpan.FromSeconds(totalSeconds);
        if (ts.TotalHours >= 1) return $"{(int)ts.TotalHours} h {ts.Minutes} min";
        if (ts.TotalMinutes >= 1) return $"{(int)ts.TotalMinutes} min";
        return $"{ts.Seconds} seg.";
    }
}
