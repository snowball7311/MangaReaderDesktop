using MangaReader.App.Services;
using MangaReader.App.ViewModels;
using MangaReader.Core.Enums;
using MangaReader.Core.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace MangaReader.App.Controls;

public sealed partial class ProfileCornerControl : UserControl
{
    private const AuthProviderType MsProvider = (AuthProviderType)1;
    private const AuthProviderType GoogleProvider = (AuthProviderType)2;

    private readonly ProfileContext _profileContext;

    public ProfileCornerControl()
    {
        InitializeComponent();
        _profileContext = App.Current.Services.GetRequiredService<ProfileContext>();
        Loaded += ProfileCornerControl_Loaded;
        Unloaded += ProfileCornerControl_Unloaded;
    }

    private void ProfileCornerControl_Loaded(object sender, RoutedEventArgs e)
    {
        _profileContext.ActiveProfileChanged -= OnActiveProfileChanged;
        _profileContext.ActiveProfileChanged += OnActiveProfileChanged;
        UpdateVisual(_profileContext.ActiveProfile);
    }

    private void ProfileCornerControl_Unloaded(object sender, RoutedEventArgs e)
    {
        _profileContext.ActiveProfileChanged -= OnActiveProfileChanged;
    }

    private void OnActiveProfileChanged(UserProfile profile)
    {
        DispatcherQueue.TryEnqueue(() => UpdateVisual(profile));
    }

    private async void UpdateVisual(UserProfile profile)
    {
        DisplayNameText.Text = string.IsNullOrWhiteSpace(profile.DisplayName) ? "Invitado" : profile.DisplayName;
        AvatarInitialText.Text = DisplayNameText.Text.Trim()[0..1].ToUpperInvariant();

        switch (profile.Provider)
        {
            case MsProvider:
                ProviderLabelText.Text = "Cuenta Microsoft";
                AvatarBadge.Background = new SolidColorBrush(ColorHelper.FromArgb(255, 0, 120, 212));
                break;
            case GoogleProvider:
                ProviderLabelText.Text = "Cuenta Google";
                AvatarBadge.Background = new SolidColorBrush(ColorHelper.FromArgb(255, 219, 68, 55));
                break;
            default:
                ProviderLabelText.Text = "Invitado";
                AvatarBadge.Background = new SolidColorBrush(ColorHelper.FromArgb(255, 100, 100, 110));
                break;
        }

        if (!string.IsNullOrWhiteSpace(profile.AvatarPath) && File.Exists(profile.AvatarPath))
        {
            AvatarPhotoImage.Source = await ReaderViewModel.LoadCoverBitmapFromFileAsync(profile.AvatarPath);
            AvatarPhotoImage.Visibility = Visibility.Visible;
            AvatarInitialText.Visibility = Visibility.Collapsed;
        }
        else
        {
            AvatarPhotoImage.Source = null;
            AvatarPhotoImage.Visibility = Visibility.Collapsed;
            AvatarInitialText.Visibility = Visibility.Visible;
        }
    }

    private void ManageProfile_Click(object sender, RoutedEventArgs e)
    {
        (App.Current.MainWindowInstance as MainWindow)?.NavigateToProfile();
    }

    private void OpenStats_Click(object sender, RoutedEventArgs e)
    {
        (App.Current.MainWindowInstance as MainWindow)?.NavigateToStats();
    }

    private void OpenStarredPages_Click(object sender, RoutedEventArgs e)
    {
        (App.Current.MainWindowInstance as MainWindow)?.NavigateToStarredPages();
    }

    private void OpenAccountSettings_Click(object sender, RoutedEventArgs e)
    {
        (App.Current.MainWindowInstance as MainWindow)?.NavigateToAccountSettings();
    }
}
