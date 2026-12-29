using MangaReader.App.Services;
using MangaReader.App.ViewModels;
using MangaReader.App.Views;
using MangaReader.Core.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace MangaReader.App;

public sealed partial class MainWindow : Window
{
    public MainViewModel ViewModel { get; }
    private readonly ReadingActivityMonitor _activityMonitor;
    private readonly AppUpdateService _updateService;
    private readonly GoogleDriveSyncCoordinator _syncCoordinator;
    private bool _startupUpdateCheckDone;
    private Type _lastLibraryPageType = typeof(HomePage);

    public bool IsFullScreen => AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen;
    public event Action<bool>? FullScreenChanged;

    public MainWindow(MainViewModel viewModel, ThemeService themeService)
    {
        ViewModel = viewModel;
        _activityMonitor = App.Current.Services.GetRequiredService<ReadingActivityMonitor>();
        _updateService = App.Current.Services.GetRequiredService<AppUpdateService>();
        _syncCoordinator = App.Current.Services.GetRequiredService<GoogleDriveSyncCoordinator>();
        InitializeComponent();
        _syncCoordinator.StartForegroundSyncLoop();

        string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        if (File.Exists(iconPath))
        {
            AppWindow.SetIcon(iconPath);
        }

        if (MicaController.IsSupported())
        {
            SystemBackdrop = new MicaBackdrop { Kind = MicaKind.BaseAlt };
        }
        else if (DesktopAcrylicController.IsSupported())
        {
            SystemBackdrop = new DesktopAcrylicBackdrop();
        }

        themeService.Attach(RootGrid, ThemeFadeOverlay, GlobalWarmFilterOverlay);

        ContentFrame.Navigated += ContentFrame_Navigated;
        Activated += MainWindow_Activated;
        Closed += MainWindow_Closed;
        RootGrid.Loaded += RootGrid_Loaded;

        if (RootNav.MenuItems.Count > 0)
        {
            RootNav.SelectedItem = RootNav.MenuItems[0];
            NavigateToTag("home");
        }
    }

    public void ToggleFullScreen()
    {
        SetFullScreen(!IsFullScreen);
    }

    public void SetFullScreen(bool fullScreen)
    {
        AppWindow.SetPresenter(fullScreen ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Overlapped);
        FullScreenChanged?.Invoke(fullScreen);
    }

    public void NavigateToProfile()
    {
        RootNav.IsPaneVisible = true;
        RootNav.SelectedItem = null;
        _lastLibraryPageType = typeof(ProfilePage);
        if (ContentFrame.CurrentSourcePageType != typeof(ProfilePage))
        {
            ContentFrame.Navigate(typeof(ProfilePage));
        }
    }

    public void NavigateToStats()
    {
        RootNav.IsPaneVisible = true;
        RootNav.SelectedItem = null;
        _lastLibraryPageType = typeof(StatsPage);
        if (ContentFrame.CurrentSourcePageType != typeof(StatsPage))
        {
            ContentFrame.Navigate(typeof(StatsPage));
        }
    }

    public void NavigateToStarredPages()
    {
        RootNav.IsPaneVisible = true;
        RootNav.SelectedItem = null;
        _lastLibraryPageType = typeof(StarredPagesPage);
        if (ContentFrame.CurrentSourcePageType != typeof(StarredPagesPage))
        {
            ContentFrame.Navigate(typeof(StarredPagesPage));
        }
    }

    public void NavigateToAccountSettings()
    {
        RootNav.IsPaneVisible = true;
        RootNav.SelectedItem = RootNav.FooterMenuItems[0];
        _lastLibraryPageType = typeof(SettingsPage);
        if (ContentFrame.CurrentSourcePageType != typeof(SettingsPage))
        {
            ContentFrame.Navigate(typeof(SettingsPage));
        }
    }

    private void MainWindow_Activated(object sender, WindowActivatedEventArgs args)
    {
        _activityMonitor.SetWindowFocus(args.WindowActivationState != WindowActivationState.Deactivated);
    }

    private async void RootGrid_Loaded(object sender, RoutedEventArgs e)
    {
        if (_startupUpdateCheckDone) return;
        _startupUpdateCheckDone = true;

        var (info, _) = await _updateService.CheckForUpdatesAsync();
        if (info is null || !info.IsUpdateAvailable) return;

        DispatcherQueue.TryEnqueue(async () => await ShowUpdatePopupAsync(info));
    }

    private async Task ShowUpdatePopupAsync(AppUpdateInfo info)
    {
        try
        {
            string notes = info.ReleaseNotes.Length > 400
                ? info.ReleaseNotes[..400] + "..."
                : info.ReleaseNotes;

            var dialog = new ContentDialog
            {
                Title = $"Nueva versión disponible: {info.TagName}",
                Content = $"Versión instalada: v{AppUpdateService.CurrentVersionString}\nNueva versión: {info.TagName}\n\n{notes}",
                PrimaryButtonText = info.DownloadUrl is not null ? "Actualizar ahora" : "Abrir en GitHub",
                CloseButtonText = "Más tarde",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = RootGrid.XamlRoot
            };

            var result = await dialog.ShowAsync();
            if (result != ContentDialogResult.Primary) return;

            if (info.DownloadUrl is not null)
            {
                var (ok, error) = await _updateService.DownloadAndRunInstallerAsync(info);
                if (ok)
                {
                    Application.Current.Exit();
                }
                else if (!string.IsNullOrWhiteSpace(error))
                {
                    var errDialog = new ContentDialog
                    {
                        Title = "Error al actualizar",
                        Content = error,
                        CloseButtonText = "Entendido",
                        XamlRoot = RootGrid.XamlRoot
                    };
                    await errDialog.ShowAsync();
                }
            }
            else
            {
                await Windows.System.Launcher.LaunchUriAsync(new Uri(info.HtmlUrl));
            }
        }
        catch
        {
        }
    }

    private void RootNav_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer is NavigationViewItem item && item.Tag is string tag)
        {
            ViewModel.SelectSection(tag);
            NavigateToTag(tag);
        }
    }

    private void NavigateToTag(string tag)
    {
        Type targetPage = tag switch
        {
            "library" => typeof(LibraryPage),
            "import" => typeof(ImportPage),
            "settings" => typeof(SettingsPage),
            _ => typeof(HomePage)
        };

        _lastLibraryPageType = targetPage;
        RootNav.IsPaneVisible = true;

        if (ContentFrame.CurrentSourcePageType != targetPage)
        {
            ContentFrame.Navigate(targetPage);
        }
    }

    private void ContentFrame_Navigated(object sender, Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        if (e.Content is HomePage homePage)
        {
            homePage.VolumeOpenRequested -= OnVolumeOpenRequested;
            homePage.VolumeOpenRequested += OnVolumeOpenRequested;
        }
        else if (e.Content is LibraryPage libraryPage)
        {
            libraryPage.VolumeOpenRequested -= OnVolumeOpenRequested;
            libraryPage.VolumeOpenRequested += OnVolumeOpenRequested;
        }
        else if (e.Content is ReaderPage readerPage)
        {
            readerPage.CloseRequested -= OnReaderCloseRequested;
            readerPage.CloseRequested += OnReaderCloseRequested;
        }
    }

    public void OpenVolume(Guid volumeId, string? coverPath) => OnVolumeOpenRequested(volumeId, coverPath);

    private void OnVolumeOpenRequested(Guid volumeId, string? coverPath)
    {
        RootNav.IsPaneVisible = false;
        ContentFrame.Navigate(typeof(ReaderPage), new ReaderLaunchArgs(volumeId, coverPath));
    }

    private void OnReaderCloseRequested()
    {
        SetFullScreen(false);
        RootNav.IsPaneVisible = true;
        ContentFrame.Navigate(_lastLibraryPageType);
        _syncCoordinator.MarkPendingSync();
        _ = Task.Run(() => _syncCoordinator.SyncNowAsync());
    }

    private void MainWindow_Closed(object sender, WindowEventArgs args)
    {
        _syncCoordinator.StopForegroundSyncLoop();
        _activityMonitor.StopAsync(ReadingSessionEndReason.Closed).GetAwaiter().GetResult();
        if (ContentFrame.Content is ReaderPage readerPage)
        {
            readerPage.ViewModel.FlushPendingProgressAsync().GetAwaiter().GetResult();
        }
    }
}
