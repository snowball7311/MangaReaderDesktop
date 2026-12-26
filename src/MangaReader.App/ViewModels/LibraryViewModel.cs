using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using MangaReader.Core.Abstractions;
using MangaReader.Core.Models;
using MangaReader.Documents.Import;

namespace MangaReader.App.ViewModels;

public sealed record CollectionFilterItem(Guid? Id, string Name);

public sealed record LibraryVolumeRow(
    Guid VolumeId,
    Guid SeriesId,
    string SeriesTitle,
    Guid? CollectionId,
    string VolumeLabel,
    string FileName,
    string FilePath,
    double DisplayOrder,
    string FormatText,
    int PageCount,
    bool IsMissing,
    bool NeedsOrderReview,
    string? ThumbnailPath,
    string ProgressText);

public sealed partial class LibraryViewModel : ObservableObject
{
    private readonly ILibraryRepository _libraryRepository;
    private readonly IProgressRepository _progressRepository;
    private readonly LibraryImportService _importService;
    private readonly List<LibraryVolumeRow> _allVolumes = [];

    public ObservableCollection<CollectionFilterItem> CollectionFilters { get; } = [];
    public ObservableCollection<LibraryVolumeRow> Volumes { get; } = [];

    [ObservableProperty]
    public partial CollectionFilterItem? SelectedCollectionFilter { get; set; }

    [ObservableProperty]
    public partial bool CanDeleteSelectedCollection { get; set; }

    [ObservableProperty]
    public partial string SearchQuery { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsEmpty { get; set; } = true;

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    public LibraryViewModel(
        ILibraryRepository libraryRepository,
        IProgressRepository progressRepository,
        LibraryImportService importService)
    {
        _libraryRepository = libraryRepository;
        _progressRepository = progressRepository;
        _importService = importService;
    }

    partial void OnSelectedCollectionFilterChanged(CollectionFilterItem? value)
    {
        CanDeleteSelectedCollection = value?.Id is not null;
        ApplyFilter();
    }

    partial void OnSearchQueryChanged(string value) => ApplyFilter();

    public async Task LoadAsync()
    {
        var previousCollectionId = SelectedCollectionFilter?.Id;

        var collections = await _libraryRepository.GetCollectionsAsync();
        CollectionFilters.Clear();
        CollectionFilters.Add(new CollectionFilterItem(null, "Todas las colecciones"));
        foreach (var col in collections)
        {
            CollectionFilters.Add(new CollectionFilterItem(col.Id, col.Name));
        }

        SelectedCollectionFilter = CollectionFilters.FirstOrDefault(c => c.Id == previousCollectionId)
            ?? CollectionFilters[0];

        var seriesList = await _libraryRepository.GetSeriesAsync();
        _allVolumes.Clear();

        foreach (var series in seriesList)
        {
            var vols = await _libraryRepository.GetVolumesBySeriesAsync(series.Id);
            foreach (var vol in vols)
            {
                bool exists = File.Exists(vol.FilePath);
                if (exists == vol.IsMissing)
                {
                    await _libraryRepository.MarkVolumeMissingAsync(vol.Id, !exists);
                    vol.IsMissing = !exists;
                }

                var progress = await _progressRepository.GetProgressAsync(vol.Id);
                int pct = progress is null ? 0 : (int)Math.Round(progress.CompletionPercent, MidpointRounding.AwayFromZero);

                _allVolumes.Add(new LibraryVolumeRow(
                    VolumeId: vol.Id,
                    SeriesId: series.Id,
                    SeriesTitle: series.Title,
                    CollectionId: series.CollectionId,
                    VolumeLabel: vol.VolumeLabel,
                    FileName: Path.GetFileName(vol.FilePath),
                    FilePath: vol.FilePath,
                    DisplayOrder: vol.DisplayOrder,
                    FormatText: vol.Format.ToString().ToUpperInvariant(),
                    PageCount: vol.PageCount,
                    IsMissing: vol.IsMissing,
                    NeedsOrderReview: vol.NeedsOrderReview,
                    ThumbnailPath: !string.IsNullOrWhiteSpace(vol.ThumbnailPath) && File.Exists(vol.ThumbnailPath) ? vol.ThumbnailPath : null,
                    ProgressText: pct > 0 ? $"Completado: {pct} %" : "Sin iniciar"));
            }
        }

        ApplyFilter();
    }

    private void ApplyFilter()
    {
        IEnumerable<LibraryVolumeRow> query = _allVolumes;

        if (SelectedCollectionFilter?.Id is Guid colId)
        {
            query = query.Where(v => v.CollectionId == colId);
        }

        if (!string.IsNullOrWhiteSpace(SearchQuery))
        {
            string term = SearchQuery.Trim();
            query = query.Where(v =>
                v.SeriesTitle.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                v.VolumeLabel.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                v.FileName.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        var filtered = query.ToList();
        Volumes.Clear();
        foreach (var row in filtered)
        {
            Volumes.Add(row);
        }

        IsEmpty = Volumes.Count == 0;
        StatusMessage = _allVolumes.Count == 0
            ? "Todavía no hay tomos importados."
            : $"{Volumes.Count} de {_allVolumes.Count} tomos visibles";
    }

    public async Task CreateCollectionAsync(string name, string? description = null)
    {
        if (string.IsNullOrWhiteSpace(name)) return;

        var collection = new Collection
        {
            Name = name.Trim(),
            Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
            LastModifiedByDeviceId = Environment.MachineName
        };
        await _libraryRepository.UpsertCollectionAsync(collection);
        await LoadAsync();
        StatusMessage = $"Colección creada: {collection.Name}";
    }

    public async Task DeleteSelectedCollectionAsync()
    {
        if (SelectedCollectionFilter?.Id is not Guid colId) return;
        string name = SelectedCollectionFilter.Name;
        await _libraryRepository.DeleteCollectionAsync(colId);
        SelectedCollectionFilter = CollectionFilters.FirstOrDefault();
        await LoadAsync();
        StatusMessage = $"Colección eliminada: {name} (los tomos se conservaron).";
    }

    public async Task DeleteVolumeAsync(Guid volumeId, string label)
    {
        await _libraryRepository.DeleteVolumeAsync(volumeId);
        await LoadAsync();
        StatusMessage = $"Tomo eliminado de la biblioteca: {label} (el archivo original no se borró).";
    }

    public async Task AssignSeriesToCollectionAsync(Guid seriesId, Guid? collectionId)
    {
        var seriesList = await _libraryRepository.GetSeriesAsync();
        var target = seriesList.FirstOrDefault(s => s.Id == seriesId);
        if (target is null) return;

        target.CollectionId = collectionId;
        target.UpdatedAtUtc = DateTimeOffset.UtcNow;
        target.LastModifiedByDeviceId = Environment.MachineName;
        target.SyncVersion++;

        await _libraryRepository.UpsertSeriesAsync(target);
        await LoadAsync();
        StatusMessage = $"Colección actualizada para \"{target.Title}\".";
    }

    public async Task RelocateVolumeAsync(Guid volumeId, string newFilePath)
    {
        await _libraryRepository.UpdateVolumePathAsync(volumeId, newFilePath);
        await LoadAsync();
        StatusMessage = "Archivo reubicado correctamente.";
    }

    public async Task UpdateVolumeOrderAsync(Guid volumeId, double newOrder, string newLabel)
    {
        await _libraryRepository.UpdateVolumeOrderAsync(volumeId, newOrder, newLabel, needsReview: false);
        await LoadAsync();
        StatusMessage = "Orden actualizado.";
    }

    public async Task CopyVolumeToManagedLibraryAsync(Guid volumeId, string? customLibraryRoot)
    {
        string destination = await _importService.CopyToManagedLibraryAsync(volumeId, customLibraryRoot);
        await LoadAsync();
        StatusMessage = $"Copiado a biblioteca administrada: {destination}";
    }
}
