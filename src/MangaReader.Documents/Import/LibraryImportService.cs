using MangaReader.Core.Abstractions;
using MangaReader.Core.Enums;
using MangaReader.Core.Models;
using MangaReader.Core.Parsing;

namespace MangaReader.Documents.Import;

public enum ImportItemStatus
{
    Imported = 0,
    SkippedDuplicatePath = 1,
    SkippedDuplicateHash = 2,
    SkippedUnsupported = 3,
    Failed = 4,
    LinkedExisting = 5,
    PossiblePerceptualMatch = 6
}

public sealed record ImportItemResult(
    string SourcePath,
    ImportItemStatus Status,
    Volume? Volume,
    string? Message = null);

public sealed record ImportBatchSummary(
    IReadOnlyList<ImportItemResult> Items,
    string? CreatedCollectionName = null)
{
    public int ImportedCount => Items.Count(i => i.Status is ImportItemStatus.Imported or ImportItemStatus.LinkedExisting);
    public int LinkedCount => Items.Count(i => i.Status == ImportItemStatus.LinkedExisting);
    public int DuplicateCount => Items.Count(i => i.Status is ImportItemStatus.SkippedDuplicatePath or ImportItemStatus.SkippedDuplicateHash);
    public int ReviewNeededCount => Items.Count(i => i.Volume?.NeedsOrderReview == true || i.Status == ImportItemStatus.PossiblePerceptualMatch);
    public int FailedCount => Items.Count(i => i.Status == ImportItemStatus.Failed);
}

public sealed class LibraryImportService
{
    private static readonly HashSet<string> CandidateExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cbz", ".cbr", ".pdf"
    };

    private readonly ILibraryRepository _libraryRepository;
    private readonly IDocumentReaderFactory _readerFactory;
    private readonly IAppPaths _appPaths;

    public LibraryImportService(
        ILibraryRepository libraryRepository,
        IDocumentReaderFactory readerFactory,
        IAppPaths appPaths)
    {
        _libraryRepository = libraryRepository;
        _readerFactory = readerFactory;
        _appPaths = appPaths;
    }

    public async Task<ImportBatchSummary> ImportFilesAsync(
        IEnumerable<string> filePaths,
        Guid? targetSeriesId = null,
        Guid? targetCollectionId = null,
        string? collectionNameHint = null,
        CancellationToken cancellationToken = default)
    {
        var results = new List<ImportItemResult>();
        var existingSeries = (await _libraryRepository.GetSeriesAsync(targetCollectionId, cancellationToken).ConfigureAwait(false)).ToList();

        foreach (var rawPath in filePaths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string fullPath = Path.GetFullPath(rawPath);

            try
            {
                var item = await ImportSingleAsync(fullPath, targetSeriesId, targetCollectionId, existingSeries, cancellationToken)
                    .ConfigureAwait(false);
                results.Add(item);
            }
            catch (Exception ex)
            {
                results.Add(new ImportItemResult(fullPath, ImportItemStatus.Failed, null, ex.Message));
            }
        }

        return new ImportBatchSummary(results, collectionNameHint);
    }

    public async Task<ImportBatchSummary> ImportFolderAsync(
        string folderPath,
        bool includeSubfolders = true,
        Guid? targetSeriesId = null,
        Guid? targetCollectionId = null,
        CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(folderPath))
        {
            throw new DirectoryNotFoundException($"No se encontró la carpeta: {folderPath}");
        }

        string? createdCollectionName = null;
        if (!targetCollectionId.HasValue)
        {
            string folderName = new DirectoryInfo(folderPath).Name.Trim();
            if (!string.IsNullOrWhiteSpace(folderName))
            {
                var collections = await _libraryRepository.GetCollectionsAsync(cancellationToken).ConfigureAwait(false);
                var existing = collections.FirstOrDefault(c => string.Equals(c.Name, folderName, StringComparison.OrdinalIgnoreCase));
                if (existing is not null)
                {
                    targetCollectionId = existing.Id;
                }
                else
                {
                    var newCol = new Collection
                    {
                        Name = folderName,
                        LastModifiedByDeviceId = Environment.MachineName
                    };
                    await _libraryRepository.UpsertCollectionAsync(newCol, cancellationToken).ConfigureAwait(false);
                    targetCollectionId = newCol.Id;
                    createdCollectionName = newCol.Name;
                }
            }
        }

        var option = includeSubfolders ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        var files = Directory.EnumerateFiles(folderPath, "*.*", option)
            .Where(p => CandidateExtensions.Contains(Path.GetExtension(p)))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return await ImportFilesAsync(files, targetSeriesId, targetCollectionId, createdCollectionName, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Copia manualmente un tomo ya importado a la ubicación administrada seleccionada.
    /// Nunca se invoca automáticamente durante la importación.
    /// </summary>
    public async Task<string> CopyToManagedLibraryAsync(
        Guid volumeId,
        string? customLibraryRoot = null,
        CancellationToken cancellationToken = default)
    {
        var volume = await _libraryRepository.GetVolumeByIdAsync(volumeId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("No se encontró el tomo en la biblioteca.");

        if (!File.Exists(volume.FilePath))
        {
            await _libraryRepository.MarkVolumeMissingAsync(volumeId, true, cancellationToken).ConfigureAwait(false);
            throw new FileNotFoundException("El archivo original no está disponible.", volume.FilePath);
        }

        string root = string.IsNullOrWhiteSpace(customLibraryRoot)
            ? _appPaths.DefaultManagedLibraryDirectory
            : customLibraryRoot;

        Directory.CreateDirectory(root);
        string destPath = Path.Combine(root, Path.GetFileName(volume.FilePath));

        if (!string.Equals(Path.GetFullPath(volume.FilePath), Path.GetFullPath(destPath), StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(volume.FilePath, destPath, overwrite: false);
        }

        await _libraryRepository.UpdateVolumePathAsync(volumeId, destPath, cancellationToken).ConfigureAwait(false);
        return destPath;
    }

    private async Task<ImportItemResult> ImportSingleAsync(
        string fullPath,
        Guid? targetSeriesId,
        Guid? targetCollectionId,
        List<Series> cachedSeries,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(fullPath))
        {
            return new ImportItemResult(fullPath, ImportItemStatus.Failed, null, "El archivo no existe.");
        }

        // Nivel 0: duplicado local por misma ruta física ya presente.
        var existingByPath = await _libraryRepository.FindVolumeByPathAsync(fullPath, cancellationToken).ConfigureAwait(false);
        if (existingByPath is not null && !existingByPath.IsMissing && !string.IsNullOrWhiteSpace(existingByPath.FilePath) && File.Exists(existingByPath.FilePath))
        {
            return new ImportItemResult(fullPath, ImportItemStatus.SkippedDuplicatePath, existingByPath, "Ya importado localmente desde esta ruta.");
        }

        var format = await _readerFactory.DetectFormatAsync(fullPath, cancellationToken).ConfigureAwait(false);
        if (format == DocumentFormat.Unknown)
        {
            return new ImportItemResult(fullPath, ImportItemStatus.SkippedUnsupported, null, "Formato no reconocido.");
        }

        // Nivel 2a: SHA-256 binario exacto.
        string fileHash = (await FileHasher.ComputeSha256Async(fullPath, cancellationToken).ConfigureAwait(false)).ToLowerInvariant();
        var existingByHash = await _libraryRepository.FindVolumeByHashAsync(fileHash, cancellationToken).ConfigureAwait(false);
        if (existingByHash is not null)
        {
            if (IsLocallyAvailable(existingByHash))
            {
                return new ImportItemResult(fullPath, ImportItemStatus.SkippedDuplicateHash, existingByHash, "Ya importado localmente en este equipo (mismo archivo SHA-256).");
            }

            // Tomo registrado en la cuenta (sincronizado) o movido: asociar archivo local y generar carátula.
            return await LinkToExistingVolumeAsync(existingByHash, fullPath, fileHash, format, null, cancellationToken, "Archivo vinculado al tomo sincronizado (mismo SHA-256).")
                .ConfigureAwait(false);
        }

        // Nivel 2b y Nivel 3: hash de contenido normalizado + dHash perceptual (CBZ/CBR).
        ContentFingerprintResult? fingerprint = null;
        if (format is DocumentFormat.Cbz or DocumentFormat.Cbr)
        {
            try
            {
                fingerprint = ContentFingerprint.ComputeForArchive(fullPath);
            }
            catch
            {
                fingerprint = null;
            }
        }

        if (fingerprint is not null && !string.IsNullOrWhiteSpace(fingerprint.ContentHash))
        {
            var existingByContent = await _libraryRepository.FindVolumeByContentHashAsync(fingerprint.ContentHash, cancellationToken).ConfigureAwait(false);
            if (existingByContent is not null)
            {
                if (IsLocallyAvailable(existingByContent))
                {
                    return new ImportItemResult(fullPath, ImportItemStatus.SkippedDuplicateHash, existingByContent, "Ya importado localmente (mismo contenido normalizado).");
                }

                return await LinkToExistingVolumeAsync(existingByContent, fullPath, fileHash, format, fingerprint, cancellationToken, "Archivo vinculado al tomo sincronizado (mismo contenido normalizado).")
                    .ConfigureAwait(false);
            }
        }

        // Nivel 3: detección perceptual (no fusiona automáticamente, avisa para revisión).
        if (fingerprint is not null && fingerprint.PerceptualHashes.Count > 0)
        {
            var allVolumes = await _libraryRepository.GetAllVolumesAsync(cancellationToken).ConfigureAwait(false);
            foreach (var candidate in allVolumes)
            {
                if (candidate.PageCount != fingerprint.PageCount || string.IsNullOrWhiteSpace(candidate.PerceptualHashesJson))
                    continue;

                var candidateHashes = ContentFingerprint.ParseHashList(candidate.PerceptualHashesJson);
                double similarity = ContentFingerprint.ComputeSimilarityRatio(fingerprint.PerceptualHashes, candidateHashes);
                if (similarity >= ContentFingerprint.MinMatchRatioForPossibleMatch)
                {
                    int pct = (int)Math.Round(similarity * 100);
                    return new ImportItemResult(
                        fullPath,
                        ImportItemStatus.PossiblePerceptualMatch,
                        candidate,
                        $"Posible coincidencia visual ({pct} %) con «{candidate.Title}». Verificá si es la misma edición antes de fusionar.");
                }
            }
        }

        var parsed = VolumeOrderParser.Parse(fullPath);
        Guid seriesId = await ResolveSeriesIdAsync(parsed.SeriesTitleGuess, targetSeriesId, targetCollectionId, cachedSeries, cancellationToken)
            .ConfigureAwait(false);

        var volumeId = Guid.NewGuid();
        var (pageCount, coverPath, thumbPath) = await ExtractCoverAndThumbAsync(volumeId, fullPath, cancellationToken).ConfigureAwait(false);

        var now = DateTimeOffset.UtcNow;
        var volume = new Volume
        {
            Id = volumeId,
            SeriesId = seriesId,
            Title = Path.GetFileNameWithoutExtension(fullPath),
            DisplayOrder = parsed.DisplayOrder ?? 0,
            VolumeLabel = parsed.VolumeLabel,
            FilePath = fullPath,
            FileHash = fileHash,
            ContentHash = fingerprint?.ContentHash ?? string.Empty,
            PageHashesJson = fingerprint?.PageHashesJson,
            PerceptualHashesJson = fingerprint?.PerceptualHashesJson,
            Format = format,
            PageCount = pageCount,
            NeedsOrderReview = parsed.NeedsManualReview,
            IsMissing = false,
            CoverPath = coverPath,
            ThumbnailPath = thumbPath,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            LastModifiedByDeviceId = Environment.MachineName
        };

        await _libraryRepository.UpsertVolumeAsync(volume, cancellationToken).ConfigureAwait(false);
        return new ImportItemResult(fullPath, ImportItemStatus.Imported, volume);
    }

    private static bool IsLocallyAvailable(Volume volume) =>
        !volume.IsMissing && !string.IsNullOrWhiteSpace(volume.FilePath) && File.Exists(volume.FilePath);

    private async Task<ImportItemResult> LinkToExistingVolumeAsync(
        Volume existing,
        string fullPath,
        string fileHash,
        DocumentFormat format,
        ContentFingerprintResult? precomputedFingerprint,
        CancellationToken cancellationToken,
        string message)
    {
        var fingerprint = precomputedFingerprint;
        if (fingerprint is null && string.IsNullOrWhiteSpace(existing.ContentHash) && format is DocumentFormat.Cbz or DocumentFormat.Cbr)
        {
            try
            {
                fingerprint = ContentFingerprint.ComputeForArchive(fullPath);
            }
            catch
            {
                fingerprint = null;
            }
        }

        bool needsCover = string.IsNullOrWhiteSpace(existing.CoverPath) || !File.Exists(existing.CoverPath);
        bool needsThumb = string.IsNullOrWhiteSpace(existing.ThumbnailPath) || !File.Exists(existing.ThumbnailPath);

        int pageCount = existing.PageCount;
        string? coverPath = needsCover ? null : existing.CoverPath;
        string? thumbPath = needsThumb ? null : existing.ThumbnailPath;

        if (needsCover || needsThumb || pageCount <= 0)
        {
            var extracted = await ExtractCoverAndThumbAsync(existing.Id, fullPath, cancellationToken).ConfigureAwait(false);
            if (pageCount <= 0) pageCount = extracted.PageCount;
            if (needsCover) coverPath = extracted.CoverPath;
            if (needsThumb) thumbPath = extracted.ThumbPath;
        }

        await _libraryRepository.AttachLocalFileAsync(
            existing.Id,
            fullPath,
            fileHash,
            fingerprint?.ContentHash ?? existing.ContentHash ?? string.Empty,
            fingerprint?.PageHashesJson,
            fingerprint?.PerceptualHashesJson,
            format,
            pageCount,
            coverPath,
            thumbPath,
            cancellationToken).ConfigureAwait(false);

        var updated = await _libraryRepository.GetVolumeByIdAsync(existing.Id, cancellationToken).ConfigureAwait(false) ?? existing;
        return new ImportItemResult(fullPath, ImportItemStatus.LinkedExisting, updated, message);
    }

    private async Task<(int PageCount, string? CoverPath, string? ThumbPath)> ExtractCoverAndThumbAsync(
        Guid volumeId,
        string fullPath,
        CancellationToken cancellationToken)
    {
        int pageCount = 0;
        string? coverPath = null;
        string? thumbPath = null;

        await using (var reader = await _readerFactory.OpenAsync(fullPath, cancellationToken).ConfigureAwait(false))
        {
            pageCount = reader.PageCount;
            if (pageCount > 0)
            {
                var coverBytes = await reader.ExtractCoverAsync(600, 900, cancellationToken).ConfigureAwait(false);
                if (coverBytes.Length > 0)
                {
                    Directory.CreateDirectory(_appPaths.CoversDirectory);
                    Directory.CreateDirectory(_appPaths.ThumbnailsDirectory);

                    coverPath = Path.Combine(_appPaths.CoversDirectory, $"{volumeId}.webp");
                    await File.WriteAllBytesAsync(coverPath, coverBytes, cancellationToken).ConfigureAwait(false);

                    var thumbBytes = ImageResizer.ResizeToWebp(coverBytes, 240, 360, quality: 80);
                    thumbPath = Path.Combine(_appPaths.ThumbnailsDirectory, $"{volumeId}.webp");
                    await File.WriteAllBytesAsync(thumbPath, thumbBytes, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        return (pageCount, coverPath, thumbPath);
    }

    private async Task<Guid> ResolveSeriesIdAsync(
        string seriesTitleGuess,
        Guid? targetSeriesId,
        Guid? targetCollectionId,
        List<Series> cachedSeries,
        CancellationToken cancellationToken)
    {
        if (targetSeriesId.HasValue)
        {
            return targetSeriesId.Value;
        }

        string title = string.IsNullOrWhiteSpace(seriesTitleGuess) ? "Sin serie" : seriesTitleGuess;
        var match = cachedSeries.FirstOrDefault(s => string.Equals(s.Title, title, StringComparison.OrdinalIgnoreCase));
        if (match is not null)
        {
            return match.Id;
        }

        var newSeries = new Series
        {
            Title = title,
            CollectionId = targetCollectionId,
            DefaultDirection = ReadingDirection.RightToLeft,
            LastModifiedByDeviceId = Environment.MachineName
        };

        await _libraryRepository.UpsertSeriesAsync(newSeries, cancellationToken).ConfigureAwait(false);
        cachedSeries.Add(newSeries);
        return newSeries.Id;
    }
}
