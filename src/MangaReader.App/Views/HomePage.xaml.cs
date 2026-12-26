using MangaReader.App.Services;
using MangaReader.App.ViewModels;
using MangaReader.Core.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace MangaReader.App.Views;

public sealed partial class HomePage : Page
{
    public HomeViewModel ViewModel { get; }
    private readonly ProfileContext _profileContext;

    public event Action<Guid, string?>? VolumeOpenRequested;

    public HomePage()
    {
        ViewModel = App.Current.Services.GetRequiredService<HomeViewModel>();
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

    private void ActiveReadingsGrid_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is ActiveCardDisplay card)
        {
            VolumeOpenRequested?.Invoke(card.VolumeId, card.CoverPath);
        }
    }
}
