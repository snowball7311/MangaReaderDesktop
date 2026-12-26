using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using MangaReader.App.Services;
using MangaReader.Core.Abstractions;
using MangaReader.Core.Enums;

namespace MangaReader.App.ViewModels;

public sealed record StatRowDisplay(string Title, string Subtitle, string DurationText);

public sealed partial class StatsViewModel : ObservableObject
{
    private const AuthProviderType GoogleProvider = (AuthProviderType)2;
    private readonly IReadingStatsRepository _statsRepository;
    private readonly ProfileContext _profileContext;
    private readonly GoogleDriveSyncCoordinator _syncCoordinator;

    public ObservableCollection<StatRowDisplay> SeriesStats { get; } = [];
    public ObservableCollection<StatRowDisplay> CollectionStats { get; } = [];
    public ObservableCollection<StatRowDisplay> RecentHistory { get; } = [];

    [ObservableProperty]
    public partial string ProfileHeaderText { get; set; } = string.Empty;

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

        var summary = await _statsRepository.GetStatsSummaryAsync(50);
        TotalTimeText = FormatDuration(summary.TotalActiveSeconds);
        TotalSessionsText = summary.TotalSessions == 1 ? "1 sesión" : $"{summary.TotalSessions} sesiones";
        IsEmpty = summary.TotalSessions == 0;

        SeriesStats.Clear();
        foreach (var s in summary.BySeries)
        {
            string col = string.IsNullOrWhiteSpace(s.CollectionName) ? "Sin colección" : s.CollectionName;
            string ses = s.SessionCount == 1 ? "1 sesión" : $"{s.SessionCount} sesiones";
            SeriesStats.Add(new StatRowDisplay(s.SeriesTitle, $"{col} · {ses}", FormatDuration(s.TotalSeconds)));
        }

        CollectionStats.Clear();
        foreach (var c in summary.ByCollection)
        {
            string ser = c.SeriesCount == 1 ? "1 serie" : $"{c.SeriesCount} series";
            CollectionStats.Add(new StatRowDisplay(c.CollectionName, ser, FormatDuration(c.TotalSeconds)));
        }

        RecentHistory.Clear();
        foreach (var h in summary.RecentHistory)
        {
            string reason = h.EndReason switch
            {
                ReadingSessionEndReason.IdleTimeout => "Pausa por inactividad",
                ReadingSessionEndReason.AppCrashRecovered => "Recuperada tras cierre",
                ReadingSessionEndReason.SwitchedVolume => "Cambio de tomo",
                ReadingSessionEndReason.SignedOut => "Cierre de sesión",
                _ => "Finalizada"
            };
            string dateText = h.StartedAtUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm");
            RecentHistory.Add(new StatRowDisplay($"{h.SeriesTitle} — {h.VolumeLabel}", $"{dateText} · {reason}", FormatDuration(h.ActiveSeconds)));
        }
    }

    public static string FormatDuration(long totalSeconds)
    {
        if (totalSeconds <= 0) return "0 min";
        var ts = TimeSpan.FromSeconds(totalSeconds);
        if (ts.TotalHours >= 1)
        {
            return $"{(int)ts.TotalHours} h {ts.Minutes} min";
        }
        if (ts.TotalMinutes >= 1)
        {
            return $"{(int)ts.TotalMinutes} min";
        }
        return $"{ts.Seconds} s";
    }
}
