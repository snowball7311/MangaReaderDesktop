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
    private Type _lastLibraryPageType = typeof(HomePage);

    public bool IsFullScreen => AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen;
    public event Action<bool>? FullScreenChanged;

    public MainWindow(MainViewModel viewModel, ThemeService themeService)
    {
        ViewModel = viewModel;
        _activityMonitor = App.Current.Services.GetRequiredService<ReadingActivityMonitor>();
        InitializeComponent();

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
    }

    private void MainWindow_Closed(object sender, WindowEventArgs args)
    {
        _activityMonitor.StopAsync(ReadingSessionEndReason.Closed).GetAwaiter().GetResult();
        if (ContentFrame.Content is ReaderPage readerPage)
        {
            readerPage.ViewModel.FlushPendingProgressAsync().GetAwaiter().GetResult();
        }
    }
}
