using MangaReader.App.Services;
using MangaReader.App.ViewModels;
using MangaReader.Core.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace MangaReader.App.Views;

public sealed partial class SettingsPage : Page
{
    private const AuthProviderType GoogleProvider = (AuthProviderType)2;

    public SettingsViewModel ViewModel { get; }
    private readonly GoogleDriveSyncCoordinator _syncCoordinator;

    public SettingsPage()
    {
        ViewModel = App.Current.Services.GetRequiredService<SettingsViewModel>();
        _syncCoordinator = App.Current.Services.GetRequiredService<GoogleDriveSyncCoordinator>();
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _syncCoordinator.SyncStateChanged -= OnSyncStateChanged;
        _syncCoordinator.SyncStateChanged += OnSyncStateChanged;
        await ViewModel.LoadAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _syncCoordinator.SyncStateChanged -= OnSyncStateChanged;
    }

    private void OnSyncStateChanged()
    {
        DispatcherQueue.TryEnqueue(() => ViewModel.RefreshSyncFields());
    }

    private async void SignInGoogleButton_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.SignInWithProviderAsync(GoogleProvider);
        if (!ViewModel.IsAuthenticated && !string.IsNullOrWhiteSpace(ViewModel.AuthMessage))
        {
            var dialog = new ContentDialog
            {
                Title = "No se pudo iniciar sesión con Google",
                Content = ViewModel.AuthMessage,
                CloseButtonText = "Entendido",
                XamlRoot = XamlRoot
            };
            await dialog.ShowAsync();
        }
    }

    private async void SignOutButton_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.SignOutAsync();
    }

    private async void SyncNowButton_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.SyncNowAsync();
    }

    private async void SaveProfileNameButton_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.SaveProfileDisplayNameAsync(ProfileNameBox.Text);
    }

    private async void ChangeLibraryFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker();
        picker.FileTypeFilter.Add("*");

        var hwnd = WindowNative.GetWindowHandle(App.Current.MainWindowInstance);
        InitializeWithWindow.Initialize(picker, hwnd);

        var folder = await picker.PickSingleFolderAsync();
        if (folder is not null)
        {
            await ViewModel.SetManagedLibraryPathAsync(folder.Path);
        }
    }

    private async void CheckUpdatesButton_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.CheckForUpdatesAsync();
    }

    private async void InstallUpdateButton_Click(object sender, RoutedEventArgs e)
    {
        var (started, error) = await ViewModel.InstallPendingUpdateAsync();
        if (started)
        {
            Application.Current.Exit();
        }
        else if (!string.IsNullOrWhiteSpace(error))
        {
            var dialog = new ContentDialog
            {
                Title = "No se pudo actualizar",
                Content = error,
                CloseButtonText = "Entendido",
                XamlRoot = XamlRoot
            };
            await dialog.ShowAsync();
        }
    }
}
