using MangaReader.App.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace MangaReader.App.Views;

public sealed partial class ImportPage : Page
{
    public ImportViewModel ViewModel { get; }

    public ImportPage()
    {
        ViewModel = App.Current.Services.GetRequiredService<ImportViewModel>();
        InitializeComponent();
    }

    private async void ImportFilesButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".cbz");
            picker.FileTypeFilter.Add(".cbr");
            picker.FileTypeFilter.Add(".pdf");

            var hwnd = WindowNative.GetWindowHandle(App.Current.MainWindowInstance);
            InitializeWithWindow.Initialize(picker, hwnd);

            var files = await picker.PickMultipleFilesAsync();
            if (files is { Count: > 0 })
            {
                await ViewModel.ImportFilesAsync(files.Select(f => f.Path));
            }
        }
        catch (Exception ex)
        {
            ViewModel.SummaryText = $"No se pudieron abrir los archivos seleccionados: {ex.Message}";
        }
    }

    private async void ImportFolderButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FolderPicker();
            picker.FileTypeFilter.Add("*");

            var hwnd = WindowNative.GetWindowHandle(App.Current.MainWindowInstance);
            InitializeWithWindow.Initialize(picker, hwnd);

            var folder = await picker.PickSingleFolderAsync();
            if (folder is not null)
            {
                await ViewModel.ImportFolderAsync(folder.Path);
            }
        }
        catch (Exception ex)
        {
            ViewModel.SummaryText = $"No se pudo abrir la carpeta seleccionada: {ex.Message}";
        }
    }
}
