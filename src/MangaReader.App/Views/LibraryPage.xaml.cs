using System.Globalization;
using MangaReader.App.Services;
using MangaReader.App.ViewModels;
using MangaReader.Core.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace MangaReader.App.Views;

public sealed partial class LibraryPage : Page
{
    public LibraryViewModel ViewModel { get; }
    private readonly IPreferencesRepository _preferences;
    private readonly ProfileContext _profileContext;

    public event Action<Guid, string?>? VolumeOpenRequested;

    public LibraryPage()
    {
        ViewModel = App.Current.Services.GetRequiredService<LibraryViewModel>();
        _preferences = App.Current.Services.GetRequiredService<IPreferencesRepository>();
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

    private void OnActiveProfileChanged(MangaReader.Core.Models.UserProfile profile)
    {
        DispatcherQueue.TryEnqueue(async () => await ViewModel.LoadAsync());
    }

    private void VolumesList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is LibraryVolumeRow row)
        {
            VolumeOpenRequested?.Invoke(row.VolumeId, row.ThumbnailPath);
        }
    }

    private void OpenVolumeButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: Guid id })
        {
            var row = ViewModel.Volumes.FirstOrDefault(v => v.VolumeId == id);
            VolumeOpenRequested?.Invoke(id, row?.ThumbnailPath);
        }
    }

    private void VolumeRow_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { ContextFlyout: MenuFlyout flyout })
        {
            flyout.ShowAt(sender as FrameworkElement, e.GetPosition(sender as UIElement));
            e.Handled = true;
        }
    }

    private void MenuRead_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem { Tag: LibraryVolumeRow row })
        {
            VolumeOpenRequested?.Invoke(row.VolumeId, row.ThumbnailPath);
        }
    }

    private async void MenuAssignCollection_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem { Tag: LibraryVolumeRow row })
        {
            await AssignCollectionDialogAsync(row.SeriesId);
        }
    }

    private async void MenuRelocate_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem { Tag: LibraryVolumeRow row })
        {
            await RelocateDialogAsync(row.VolumeId);
        }
    }

    private async void MenuEditOrder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem { Tag: LibraryVolumeRow row })
        {
            await EditOrderDialogAsync(row.VolumeId, row.DisplayOrder, row.VolumeLabel);
        }
    }

    private async void MenuCopy_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem { Tag: LibraryVolumeRow row })
        {
            string? customLib = await _preferences.GetAsync(PreferenceKeys.ManagedLibraryPath);
            await ViewModel.CopyVolumeToManagedLibraryAsync(row.VolumeId, customLib);
        }
    }

    private async void MenuDelete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem { Tag: LibraryVolumeRow row }) return;

        var dialog = new ContentDialog
        {
            Title = "Eliminar tomo de la biblioteca",
            Content = $"¿Eliminar \"{row.SeriesTitle} — {row.VolumeLabel}\" de la biblioteca?\nEl archivo original en tu computadora no será borrado.",
            PrimaryButtonText = "Eliminar",
            CloseButtonText = "Cancelar",
            XamlRoot = XamlRoot
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.DeleteVolumeAsync(row.VolumeId, row.VolumeLabel);
        }
    }

    private async void NewCollectionButton_Click(object sender, RoutedEventArgs e)
    {
        var nameBox = new TextBox { Header = "Nombre de la colección", PlaceholderText = "Ej. Seinen, Favoritos, Pendientes" };
        var descBox = new TextBox { Header = "Descripción (opcional)" };
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(nameBox);
        panel.Children.Add(descBox);

        var dialog = new ContentDialog
        {
            Title = "Nueva colección",
            Content = panel,
            PrimaryButtonText = "Crear",
            CloseButtonText = "Cancelar",
            XamlRoot = XamlRoot
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary && !string.IsNullOrWhiteSpace(nameBox.Text))
        {
            await ViewModel.CreateCollectionAsync(nameBox.Text, descBox.Text);
        }
    }

    private async void DeleteCollectionButton_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedCollectionFilter?.Id is null) return;

        var dialog = new ContentDialog
        {
            Title = "Eliminar colección",
            Content = $"¿Eliminar la colección \"{ViewModel.SelectedCollectionFilter.Name}\"?\nLos tomos y archivos originales se conservarán intactos.",
            PrimaryButtonText = "Eliminar",
            CloseButtonText = "Cancelar",
            XamlRoot = XamlRoot
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            await ViewModel.DeleteSelectedCollectionAsync();
        }
    }

    private async Task AssignCollectionDialogAsync(Guid seriesId)
    {
        var combo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            DisplayMemberPath = "Name",
            ItemsSource = ViewModel.CollectionFilters.ToList(),
            SelectedIndex = 0
        };

        var dialog = new ContentDialog
        {
            Title = "Asignar serie a colección",
            Content = combo,
            PrimaryButtonText = "Guardar",
            CloseButtonText = "Cancelar",
            XamlRoot = XamlRoot
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary && combo.SelectedItem is CollectionFilterItem selected)
        {
            await ViewModel.AssignSeriesToCollectionAsync(seriesId, selected.Id);
        }
    }

    private async Task RelocateDialogAsync(Guid volumeId)
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".cbz");
        picker.FileTypeFilter.Add(".cbr");
        picker.FileTypeFilter.Add(".pdf");

        var hwnd = WindowNative.GetWindowHandle(App.Current.MainWindowInstance);
        InitializeWithWindow.Initialize(picker, hwnd);

        var file = await picker.PickSingleFileAsync();
        if (file is not null)
        {
            await ViewModel.RelocateVolumeAsync(volumeId, file.Path);
        }
    }

    private async Task EditOrderDialogAsync(Guid volumeId, double currentOrder, string currentLabel)
    {
        var orderBox = new TextBox
        {
            Header = "Número de orden (admite decimales, ej. 2.5)",
            Text = currentOrder.ToString(CultureInfo.InvariantCulture)
        };
        var labelBox = new TextBox { Header = "Etiqueta visible", Text = currentLabel };
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(orderBox);
        panel.Children.Add(labelBox);

        var dialog = new ContentDialog
        {
            Title = "Corregir orden del tomo",
            Content = panel,
            PrimaryButtonText = "Guardar",
            CloseButtonText = "Cancelar",
            XamlRoot = XamlRoot
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary &&
            double.TryParse(orderBox.Text.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double newOrder))
        {
            string label = string.IsNullOrWhiteSpace(labelBox.Text) ? $"Tomo {newOrder}" : labelBox.Text.Trim();
            await ViewModel.UpdateVolumeOrderAsync(volumeId, newOrder, label);
        }
    }
}
