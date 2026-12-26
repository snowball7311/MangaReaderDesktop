using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using MangaReader.Core.Abstractions;
using MangaReader.Core.Models;

namespace MangaReader.App.ViewModels;

public sealed record ActiveCardDisplay(
    Guid VolumeId,
    string SeriesTitle,
    string VolumeLabel,
    string? CoverPath,
    string ProgressText,
    int CompletionPercent);

public sealed partial class HomeViewModel : ObservableObject
{
    private readonly IProgressRepository _progressRepository;

    public ObservableCollection<ActiveCardDisplay> ActiveReadings { get; } = [];

    [ObservableProperty]
    public partial bool IsEmpty { get; set; } = true;

    public HomeViewModel(IProgressRepository progressRepository)
    {
        _progressRepository = progressRepository;
    }

    public async Task LoadAsync()
    {
        var items = await _progressRepository.GetTopActiveReadingsAsync(5);
        ActiveReadings.Clear();

        foreach (var item in items)
        {
            ActiveReadings.Add(new ActiveCardDisplay(
                VolumeId: item.VolumeId,
                SeriesTitle: item.SeriesTitle,
                VolumeLabel: item.VolumeLabel,
                CoverPath: !string.IsNullOrWhiteSpace(item.CoverPath) && File.Exists(item.CoverPath) ? item.CoverPath : null,
                ProgressText: $"Completado: {item.CompletionPercent} %",
                CompletionPercent: item.CompletionPercent));
        }

        IsEmpty = ActiveReadings.Count == 0;
    }
}
