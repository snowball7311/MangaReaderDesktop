using MangaReader.App.Services;
using MangaReader.App.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using Windows.System;

namespace MangaReader.App.Views;

public sealed record ReaderLaunchArgs(Guid VolumeId, string? CoverPath);

public sealed partial class ReaderPage : Page
{
    public ReaderViewModel ViewModel { get; }
    private bool _isChromeVisible = true;
    private Storyboard? _chromeStoryboard;
    private Storyboard? _showButtonStoryboard;
    private Storyboard? _loadingCoverStoryboard;

    public event Action? CloseRequested;

    public ReaderPage()
    {
        ViewModel = App.Current.Services.GetRequiredService<ReaderViewModel>();
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Focus(FocusState.Programmatic);

        App.Current.Services.GetRequiredService<ThemeService>().SetReaderActive(true);

        if (App.Current.MainWindowInstance is MainWindow mw)
        {
            mw.FullScreenChanged -= OnWindowFullScreenChanged;
            mw.FullScreenChanged += OnWindowFullScreenChanged;
            SetChromeVisible(!mw.IsFullScreen, animate: false);
        }

        Guid volumeId;
        string? initialCoverPath = null;
        if (e.Parameter is ReaderLaunchArgs launchArgs)
        {
            volumeId = launchArgs.VolumeId;
            initialCoverPath = launchArgs.CoverPath;
        }
        else if (e.Parameter is Guid id)
        {
            volumeId = id;
        }
        else
        {
            return;
        }

        // Cargar portada desde bytes en memoria para evitar el fallo de caché URI al reabrir.
        if (!string.IsNullOrWhiteSpace(initialCoverPath) && File.Exists(initialCoverPath))
        {
            ViewModel.LoadingCoverImage = await ReaderViewModel.LoadCoverBitmapFromFileAsync(initialCoverPath);
        }

        PlayLoadingCoverEnter();
        bool opened = false;
        try
        {
            opened = await ViewModel.OpenVolumeAsync(volumeId);
        }
        catch (Exception ex)
        {
            opened = false;
            ViewModel.SetError(ex.Message);
        }

        if (!opened)
        {
            _loadingCoverStoryboard?.Stop();
            LoadingCoverOverlay.Visibility = Visibility.Collapsed;

            string message = !string.IsNullOrWhiteSpace(ViewModel.ErrorMessage)
                ? ViewModel.ErrorMessage
                : "No se encontró el archivo en esta computadora. Si lo sincronizaste desde otro dispositivo, importalo o reubicalo desde Biblioteca.";

            try
            {
                var xamlRoot = XamlRoot ?? App.Current.MainWindowInstance?.Content?.XamlRoot;
                if (xamlRoot is not null)
                {
                    var dialog = new ContentDialog
                    {
                        Title = "No se pudo abrir el tomo",
                        Content = message,
                        CloseButtonText = "Volver",
                        XamlRoot = xamlRoot
                    };
                    await dialog.ShowAsync();
                }
            }
            catch
            {
                // Si el diálogo no pudo mostrarse (ej. árbol visual no listo), volvemos igual al inicio sin crashear.
            }

            CloseRequested?.Invoke();
            return;
        }

        await App.Current.Services.GetRequiredService<ReadingActivityMonitor>().StartAsync(volumeId);
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        UpdateStarIcon();
        PlayLoadingCoverExit();
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ReaderViewModel.CurrentSpreadIndex) or nameof(ReaderViewModel.PageIndicatorText))
        {
            UpdateStarIcon();
        }
    }

    private void UpdateStarIcon()
    {
        var vol = ViewModel.CurrentVolume;
        if (vol is null || StarPageIcon is null) return;
        bool starred = App.Current.Services.GetRequiredService<StarredPagesService>().IsStarred(vol, ViewModel.CurrentPageIndex);
        StarPageIcon.Glyph = starred ? "\uE735" : "\uE734";
        StarPageIcon.Foreground = starred
            ? new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(255, 255, 193, 7))
            : new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White);
    }

    private void PlayLoadingCoverEnter()
    {
        _loadingCoverStoryboard?.Stop();
        LoadingCoverOverlay.Visibility = Visibility.Visible;
        LoadingCoverOverlay.Opacity = 1.0;
        LoadingCoverScale.ScaleX = 0.58;
        LoadingCoverScale.ScaleY = 0.58;
        LoadingCoverCard.Opacity = 1.0;

        var duration = new Duration(TimeSpan.FromMilliseconds(260));
        var ease = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 4 };
        var sb = new Storyboard();

        foreach (var prop in new[] { "ScaleX", "ScaleY" })
        {
            var anim = new DoubleAnimation { From = 0.58, To = 1.0, Duration = duration, EasingFunction = ease };
            Storyboard.SetTarget(anim, LoadingCoverScale);
            Storyboard.SetTargetProperty(anim, prop);
            sb.Children.Add(anim);
        }

        _loadingCoverStoryboard = sb;
        sb.Begin();
    }

    private void PlayLoadingCoverExit()
    {
        _loadingCoverStoryboard?.Stop();
        var duration = new Duration(TimeSpan.FromMilliseconds(220));
        var sb = new Storyboard();

        foreach (var prop in new[] { "ScaleX", "ScaleY" })
        {
            var anim = new DoubleAnimation
            {
                To = 1.08,
                Duration = duration,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            Storyboard.SetTarget(anim, LoadingCoverScale);
            Storyboard.SetTargetProperty(anim, prop);
            sb.Children.Add(anim);
        }

        var fade = new DoubleAnimation
        {
            To = 0.0,
            Duration = duration,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(fade, LoadingCoverOverlay);
        Storyboard.SetTargetProperty(fade, "Opacity");
        sb.Children.Add(fade);

        sb.Completed += (_, _) =>
        {
            LoadingCoverOverlay.Visibility = Visibility.Collapsed;
        };

        _loadingCoverStoryboard = sb;
        sb.Begin();
    }

    protected override async void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        await App.Current.Services.GetRequiredService<ReadingActivityMonitor>().StopAsync(MangaReader.Core.Enums.ReadingSessionEndReason.Closed);
        App.Current.Services.GetRequiredService<ThemeService>().SetReaderActive(false);
        if (App.Current.MainWindowInstance is MainWindow mw)
        {
            mw.FullScreenChanged -= OnWindowFullScreenChanged;
        }
        await ViewModel.DisposeAsync();
        var sync = App.Current.Services.GetRequiredService<GoogleDriveSyncCoordinator>();
        if (App.Current.Services.GetRequiredService<ProfileContext>().ActiveProfile.Provider == (MangaReader.Core.Enums.AuthProviderType)2)
        {
            _ = Task.Run(() => sync.SyncNowAsync());
        }
    }

    private void OnWindowFullScreenChanged(bool isFullScreen)
    {
        SetChromeVisible(!isFullScreen, animate: true);
    }

    private void SetChromeVisible(bool visible, bool animate)
    {
        _isChromeVisible = visible;
        _chromeStoryboard?.Stop();

        TopHoverZone.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
        if (visible)
        {
            AnimateShowButtonOpacity(0);
            TopBar.Visibility = Visibility.Visible;
            BottomBar.Visibility = Visibility.Visible;
            FitContainer.Padding = new Thickness(8, 4, 8, 4);
        }
        else
        {
            FitContainer.Padding = new Thickness(0);
        }

        if (!animate)
        {
            TopBar.Opacity = visible ? 1 : 0;
            BottomBar.Opacity = visible ? 1 : 0;
            TopBarTransform.Y = visible ? 0 : -16;
            BottomBarTransform.Y = visible ? 0 : 16;
            TopBar.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            BottomBar.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        var duration = new Duration(TimeSpan.FromMilliseconds(180));
        var sb = new Storyboard();

        AddAnim(sb, TopBar, "Opacity", visible ? 1 : 0, duration);
        AddAnim(sb, BottomBar, "Opacity", visible ? 1 : 0, duration);
        AddAnim(sb, TopBarTransform, "Y", visible ? 0 : -16, duration);
        AddAnim(sb, BottomBarTransform, "Y", visible ? 0 : 16, duration);

        sb.Completed += (_, _) =>
        {
            if (!_isChromeVisible)
            {
                TopBar.Visibility = Visibility.Collapsed;
                BottomBar.Visibility = Visibility.Collapsed;
            }
        };

        _chromeStoryboard = sb;
        sb.Begin();
    }

    private static void AddAnim(Storyboard sb, DependencyObject target, string property, double to, Duration duration)
    {
        var anim = new DoubleAnimation
        {
            To = to,
            Duration = duration,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(anim, target);
        Storyboard.SetTargetProperty(anim, property);
        sb.Children.Add(anim);
    }

    private void TopHoverZone_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (!_isChromeVisible)
        {
            AnimateShowButtonOpacity(1.0);
        }
    }

    private void TopHoverZone_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        AnimateShowButtonOpacity(0.0);
    }

    private void AnimateShowButtonOpacity(double targetOpacity)
    {
        _showButtonStoryboard?.Stop();
        var sb = new Storyboard();
        AddAnim(sb, ShowBarsButton, "Opacity", targetOpacity, new Duration(TimeSpan.FromMilliseconds(160)));
        _showButtonStoryboard = sb;
        sb.Begin();
    }

    private void ToggleChrome_Click(object sender, RoutedEventArgs e)
    {
        SetChromeVisible(!_isChromeVisible, animate: true);
        Focus(FocusState.Programmatic);
    }

    private async void BackButton_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.FlushPendingProgressAsync();
        CloseRequested?.Invoke();
    }

    private async void LeftNavButton_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsRightToLeft)
            await NavigateForwardAsync();
        else
            await NavigateBackwardAsync();
    }

    private async void RightNavButton_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsRightToLeft)
            await NavigateBackwardAsync();
        else
            await NavigateForwardAsync();
    }

    private async void ReaderPage_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Left:
                e.Handled = true;
                if (ViewModel.IsRightToLeft) await NavigateForwardAsync();
                else await NavigateBackwardAsync();
                break;
            case VirtualKey.Right:
                e.Handled = true;
                if (ViewModel.IsRightToLeft) await NavigateBackwardAsync();
                else await NavigateForwardAsync();
                break;
            case VirtualKey.Space:
                e.Handled = true;
                await NavigateForwardAsync();
                break;
            case VirtualKey.H:
                e.Handled = true;
                SetChromeVisible(!_isChromeVisible, animate: true);
                break;
            case VirtualKey.F11:
                e.Handled = true;
                (App.Current.MainWindowInstance as MainWindow)?.ToggleFullScreen();
                break;
            case VirtualKey.Escape:
                e.Handled = true;
                if (App.Current.MainWindowInstance is MainWindow mw && mw.IsFullScreen)
                {
                    mw.SetFullScreen(false);
                }
                else
                {
                    await ViewModel.FlushPendingProgressAsync();
                    CloseRequested?.Invoke();
                }
                break;
        }
    }

    private async void ReaderArea_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (ViewModel.IsFitToWindow || ReaderScrollViewer.ZoomFactor <= 1.05f)
        {
            var delta = e.GetCurrentPoint((UIElement)sender).Properties.MouseWheelDelta;
            e.Handled = true;
            if (delta < 0)
                await NavigateForwardAsync();
            else if (delta > 0)
                await NavigateBackwardAsync();
        }
    }

    private async Task NavigateForwardAsync()
    {
        App.Current.Services.GetRequiredService<ReadingActivityMonitor>().RecordUserInteraction();
        var (moved, nextVolume) = await ViewModel.GoNextAsync();
        if (moved)
        {
            PlayPageTurnAnimation(forward: true);
            return;
        }

        if (nextVolume is not null)
        {
            if (ViewModel.AutoOpenNextVolume)
            {
                await ViewModel.OpenVolumeAsync(nextVolume.Id);
                await App.Current.Services.GetRequiredService<ReadingActivityMonitor>().StartAsync(nextVolume.Id);
                return;
            }

            var dialog = new ContentDialog
            {
                Title = "Fin del tomo",
                Content = $"¿Querés continuar con \"{nextVolume.VolumeLabel}\" ({nextVolume.Title})?",
                PrimaryButtonText = "Continuar",
                CloseButtonText = "Quedarme aquí",
                XamlRoot = XamlRoot
            };

            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                await ViewModel.OpenVolumeAsync(nextVolume.Id);
                await App.Current.Services.GetRequiredService<ReadingActivityMonitor>().StartAsync(nextVolume.Id);
            }
        }
    }

    private async Task NavigateBackwardAsync()
    {
        App.Current.Services.GetRequiredService<ReadingActivityMonitor>().RecordUserInteraction();
        if (await ViewModel.GoPreviousAsync())
        {
            PlayPageTurnAnimation(forward: false);
        }
    }

    private void PlayPageTurnAnimation(bool forward)
    {
        if (!ViewModel.EnablePageTurnAnimation) return;

        double dir = forward ? (ViewModel.IsRightToLeft ? -1 : 1) : (ViewModel.IsRightToLeft ? 1 : -1);
        var projection = ViewModel.IsFitToWindow ? FitBookProjection : ZoomBookProjection;
        UIElement container = ViewModel.IsFitToWindow ? FitContainer : ZoomBookContainer;

        var sb = new Storyboard();
        var rotate = new DoubleAnimation
        {
            From = dir * 10,
            To = 0,
            Duration = new Duration(TimeSpan.FromMilliseconds(180)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(rotate, projection);
        Storyboard.SetTargetProperty(rotate, "RotationY");
        sb.Children.Add(rotate);

        var fade = new DoubleAnimation
        {
            From = 0.72,
            To = 1.0,
            Duration = new Duration(TimeSpan.FromMilliseconds(180))
        };
        Storyboard.SetTarget(fade, container);
        Storyboard.SetTargetProperty(fade, "Opacity");
        sb.Children.Add(fade);

        sb.Begin();
    }

    private void ToggleStarPage_Click(object sender, RoutedEventArgs e)
    {
        var vol = ViewModel.CurrentVolume;
        if (vol is null) return;
        var starredService = App.Current.Services.GetRequiredService<StarredPagesService>();
        starredService.Toggle(vol, ViewModel.CurrentSeriesTitle, ViewModel.CurrentPageIndex, Environment.MachineName);
        App.Current.Services.GetRequiredService<GoogleDriveSyncCoordinator>().MarkPendingSync();
        UpdateStarIcon();
    }

    private async void ToggleDirection_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.ToggleDirectionAsync();
    }

    private async void ToggleLayout_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.ToggleLayoutModeAsync();
    }

    private void FitToWindow_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.IsFitToWindow = true;
        ReaderScrollViewer.ChangeView(0, 0, 1.0f);
    }

    private void FullScreen_Click(object sender, RoutedEventArgs e)
    {
        (App.Current.MainWindowInstance as MainWindow)?.ToggleFullScreen();
    }

    private void ZoomIn_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsFitToWindow)
        {
            ViewModel.IsFitToWindow = false;
            ReaderScrollViewer.ChangeView(null, null, 1.0f);
            return;
        }

        float next = Math.Min(4.0f, ReaderScrollViewer.ZoomFactor + 0.25f);
        ReaderScrollViewer.ChangeView(null, null, next);
    }

    private void ZoomOut_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsFitToWindow) return;

        float next = Math.Max(0.5f, ReaderScrollViewer.ZoomFactor - 0.25f);
        ReaderScrollViewer.ChangeView(null, null, next);
    }
}
