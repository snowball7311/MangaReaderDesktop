using CommunityToolkit.Mvvm.ComponentModel;

namespace MangaReader.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    [ObservableProperty]
    public partial string ActiveSectionTag { get; set; } = "home";

    [ObservableProperty]
    public partial string ActiveSectionTitle { get; set; } = "Inicio — Lecturas activas";

    public void SelectSection(string sectionTag)
    {
        ActiveSectionTag = sectionTag;
        ActiveSectionTitle = sectionTag switch
        {
            "home" => "Inicio — Lecturas activas",
            "library" => "Biblioteca completa",
            "import" => "Importar archivos y carpetas",
            "settings" => "Configuración y preferencias",
            _ => "Inicio — Lecturas activas"
        };
    }
}
