using MangaReader.Core.Enums;
using MangaReader.Core.Models;

namespace MangaReader.Core.Abstractions;

public interface ILibraryRepository
{
    Task UpsertCollectionAsync(Collection collection, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Collection>> GetCollectionsAsync(CancellationToken cancellationToken = default);
    Task DeleteCollectionAsync(Guid collectionId, CancellationToken cancellationToken = default);

    Task UpsertSeriesAsync(Series series, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Series>> GetSeriesAsync(Guid? collectionId = null, CancellationToken cancellationToken = default);

    Task UpsertVolumeAsync(Volume volume, CancellationToken cancellationToken = default);
    Task<Volume?> GetVolumeByIdAsync(Guid volumeId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Volume>> GetVolumesBySeriesAsync(Guid seriesId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Volume>> GetAllVolumesAsync(CancellationToken cancellationToken = default);
    Task<Volume?> FindVolumeByHashAsync(string fileHash, CancellationToken cancellationToken = default);
    Task<Volume?> FindVolumeByContentHashAsync(string contentHash, CancellationToken cancellationToken = default);
    Task<Volume?> FindVolumeByPathAsync(string filePath, CancellationToken cancellationToken = default);
    Task<Volume?> GetNextVolumeInSeriesAsync(Guid volumeId, CancellationToken cancellationToken = default);

    Task UpdateVolumeOrderAsync(Guid volumeId, double newOrder, string volumeLabel, bool needsReview, CancellationToken cancellationToken = default);
    Task MarkVolumeMissingAsync(Guid volumeId, bool isMissing, CancellationToken cancellationToken = default);
    Task UpdateVolumePathAsync(Guid volumeId, string newFilePath, CancellationToken cancellationToken = default);
    Task AttachLocalFileAsync(
        Guid volumeId,
        string filePath,
        string fileHash,
        string contentHash,
        string? pageHashesJson,
        string? perceptualHashesJson,
        DocumentFormat format,
        int pageCount,
        string? coverPath,
        string? thumbnailPath,
        CancellationToken cancellationToken = default);
    Task DeleteVolumeAsync(Guid volumeId, CancellationToken cancellationToken = default);
}

public interface IProgressRepository
{
    Task<ReadingProgress?> GetProgressAsync(Guid volumeId, CancellationToken cancellationToken = default);
    Task SaveProgressAndEventsAsync(ReadingProgress progress, IReadOnlyList<ReadingEvent> events, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ActiveReadingCardItem>> GetTopActiveReadingsAsync(int limit = 5, CancellationToken cancellationToken = default);
}

public interface IPreferencesRepository
{
    Task<string?> GetAsync(string key, CancellationToken cancellationToken = default);
    Task SetAsync(string key, string value, PreferenceScope scope = PreferenceScope.Global, CancellationToken cancellationToken = default);
}
