using MangaReader.App.Services;
using MangaReader.Core.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace MangaReader.App.Views;

public sealed record StarredPageRow(
    string Key,
    string SeriesTitle,
    string Subtitle,
    string DateText,
    string AvailabilityText,
    Guid? LocalVolumeId,
    string? CoverPath);

public sealed partial class StarredPagesPage : Page
{
    private readonly StarredPagesService _starredService;
    private readonly ILibraryRepository _libraryRepo;
    private readonly GoogleDriveSyncCoordinator _syncCoordinator;

    public StarredPagesPage()
    {
        InitializeComponent();
        _starredService = App.Current.Services.GetRequiredService<StarredPagesService>();
        _libraryRepo = App.Current.Services.GetRequiredService<ILibraryRepository>();
        _syncCoordinator = App.Current.Services.GetRequiredService<GoogleDriveSyncCoordinator>();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await LoadItemsAsync();
    }

    private async Task LoadItemsAsync()
    {
        var items = _starredService.LoadActive();
        var volumes = await _libraryRepo.GetAllVolumesAsync();

        var rows = items.Select(item =>
        {
            var matched = volumes.FirstOrDefault(v =>
                (!string.IsNullOrWhiteSpace(item.FileHash) &&
                 string.Equals(v.FileHash, item.FileHash, StringComparison.OrdinalIgnoreCase)) ||
                string.Equals(v.Id.ToString("D"), item.VolumeId, StringComparison.OrdinalIgnoreCase));

            bool hasLocal = matched is not null && !string.IsNullOrWhiteSpace(matched.FilePath) && File.Exists(matched.FilePath);
            string volPart = string.IsNullOrWhiteSpace(item.VolumeLabel) ? "" : $"{item.VolumeLabel} · ";
            string subtitle = $"{volPart}Página {item.PageIndex + 1}";
            string dateText = item.UpdatedAtUtc.ToLocalTime().ToString("dd MMM yyyy, HH:mm");

            return new StarredPageRow(
                Key: StarredPagesService.BuildKey(item.ContentHash, item.FileHash, item.VolumeId, item.PageIndex),
                SeriesTitle: string.IsNullOrWhiteSpace(item.SeriesTitle) ? "Manga" : item.SeriesTitle,
                Subtitle: subtitle,
                DateText: dateText,
                AvailabilityText: hasLocal ? "Local" : "Sincronizado",
                LocalVolumeId: hasLocal ? matched!.Id : null,
                CoverPath: hasLocal ? (matched!.CoverPath ?? matched.ThumbnailPath) : null);
        }).ToList();

        StarredListView.ItemsSource = rows;
        EmptyState.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        StarredListView.Visibility = rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void StarredListView_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is StarredPageRow row && row.LocalVolumeId is Guid volId)
        {
            (App.Current.MainWindowInstance as MainWindow)?.OpenVolume(volId, row.CoverPath);
        }
    }

    private async void RemoveStar_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string key)
        {
            _starredService.UnstarByKey(key, Environment.MachineName);
            _syncCoordinator.MarkPendingSync();
            await LoadItemsAsync();
        }
    }
}
