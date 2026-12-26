using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using MangaReader.Documents.Import;

namespace MangaReader.App.ViewModels;

public sealed partial class ImportViewModel : ObservableObject
{
    private readonly LibraryImportService _importService;

    public ObservableCollection<string> Results { get; } = [];

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial bool IncludeSubfolders { get; set; } = true;

    [ObservableProperty]
    public partial string SummaryText { get; set; } = "Seleccioná archivos CBR, CBZ o PDF, o una carpeta completa para importar.";

    public ImportViewModel(LibraryImportService importService)
    {
        _importService = importService;
    }

    public async Task ImportFilesAsync(IEnumerable<string> paths)
    {
        IsBusy = true;
        try
        {
            var summary = await _importService.ImportFilesAsync(paths);
            ApplySummary(summary);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ImportFolderAsync(string folderPath)
    {
        IsBusy = true;
        try
        {
            var summary = await _importService.ImportFolderAsync(folderPath, IncludeSubfolders);
            ApplySummary(summary);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ApplySummary(ImportBatchSummary summary)
    {
        string colInfo = string.IsNullOrWhiteSpace(summary.CreatedCollectionName)
            ? string.Empty
            : $" · Colección creada: \"{summary.CreatedCollectionName}\"";
        string linkedInfo = summary.LinkedCount > 0 ? $" · Vinculados: {summary.LinkedCount}" : string.Empty;

        SummaryText = $"Importados: {summary.ImportedCount}{linkedInfo} · Duplicados omitidos: {summary.DuplicateCount} · Por revisar: {summary.ReviewNeededCount} · Errores: {summary.FailedCount}{colInfo}";
        Results.Clear();

        foreach (var item in summary.Items)
        {
            string name = Path.GetFileName(item.SourcePath);
            string detail = item.Status switch
            {
                ImportItemStatus.Imported => item.Volume?.NeedsOrderReview == true
                    ? $"[REVISAR ORDEN] {name} ({item.Volume.PageCount} págs.)"
                    : $"[OK] {name} → {item.Volume?.VolumeLabel} ({item.Volume?.PageCount} págs.)",
                ImportItemStatus.LinkedExisting => $"[VINCULADO] {name} → {item.Message ?? "Asociado al tomo sincronizado."}",
                ImportItemStatus.PossiblePerceptualMatch => $"[REVISAR COINCIDENCIA] {name}: {item.Message}",
                ImportItemStatus.SkippedDuplicatePath => $"[DUPLICADO RUTA] {name}",
                ImportItemStatus.SkippedDuplicateHash => $"[DUPLICADO LOCAL] {name}",
                ImportItemStatus.SkippedUnsupported => $"[NO SOPORTADO] {name}",
                _ => $"[ERROR] {name}: {item.Message}"
            };

            Results.Add(detail);
        }
    }
}
