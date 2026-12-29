using MangaReader.App.Services;
using MangaReader.App.ViewModels;
using MangaReader.Core.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace MangaReader.App.Views;

public sealed partial class StatsPage : Page
{
    public StatsViewModel ViewModel { get; }
    private readonly ProfileContext _profileContext;

    public StatsPage()
    {
        ViewModel = App.Current.Services.GetRequiredService<StatsViewModel>();
        _profileContext = App.Current.Services.GetRequiredService<ProfileContext>();
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _profileContext.ActiveProfileChanged -= OnActiveProfileChanged;
        _profileContext.ActiveProfileChanged += OnActiveProfileChanged;
        await ViewModel.LoadAsync();
        if (ViewModel.IsGoogleAuthenticated)
        {
            await ViewModel.SyncAndLoadAsync();
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _profileContext.ActiveProfileChanged -= OnActiveProfileChanged;
    }

    private async void SyncNowButton_Click(object sender, Microsoft.UI.Xaml.RoutedEventArgs e)
    {
        await ViewModel.SyncAndLoadAsync();
    }

    private async void VolumeStat_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not StatVolumeAggregate item) return;

        var lines = item.Sessions
            .Select(s => $"{s.StartedAtUtc.ToLocalTime():dd/MM/yyyy HH:mm}  —  {StatsViewModel.FormatDuration(s.ActiveSeconds)}")
            .ToList();

        var dialog = new ContentDialog
        {
            Title = $"{item.SeriesTitle} · {item.VolumeLabel}",
            Content = $"Total en el período: {item.DurationText}\nSesiones ({item.Sessions.Count}):\n\n" + string.Join("\n", lines),
            CloseButtonText = "Cerrar",
            XamlRoot = XamlRoot
        };
        await dialog.ShowAsync();
    }

    private void OnActiveProfileChanged(UserProfile profile)
    {
        DispatcherQueue.TryEnqueue(async () => await ViewModel.LoadAsync());
    }
}
