using MangaReader.App.Services;
using MangaReader.App.ViewModels;
using MangaReader.Core.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace MangaReader.App.Views;

public sealed partial class ProfilePage : Page
{
    public ProfileViewModel ViewModel { get; }
    private readonly ProfileContext _profileContext;

    public ProfilePage()
    {
        ViewModel = App.Current.Services.GetRequiredService<ProfileViewModel>();
        _profileContext = App.Current.Services.GetRequiredService<ProfileContext>();
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _profileContext.ActiveProfileChanged -= OnActiveProfileChanged;
        _profileContext.ActiveProfileChanged += OnActiveProfileChanged;
        await ViewModel.LoadAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _profileContext.ActiveProfileChanged -= OnActiveProfileChanged;
    }

    private void OnActiveProfileChanged(UserProfile profile)
    {
        DispatcherQueue.TryEnqueue(async () => await ViewModel.LoadAsync());
    }

    private async void ChangeAvatarButton_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".png");
        picker.FileTypeFilter.Add(".jpg");
        picker.FileTypeFilter.Add(".jpeg");
        picker.FileTypeFilter.Add(".webp");

        var hwnd = WindowNative.GetWindowHandle(App.Current.MainWindowInstance);
        InitializeWithWindow.Initialize(picker, hwnd);

        var file = await picker.PickSingleFileAsync();
        if (file is not null)
        {
            await ViewModel.SetAvatarFromFileAsync(file.Path);
        }
    }

    private void RemoveAvatarButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ClearAvatar();
    }

    private async void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.SaveAsync();
    }
}
