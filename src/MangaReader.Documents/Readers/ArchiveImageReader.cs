using MangaReader.Core.Abstractions;
using MangaReader.Core.Enums;
using MangaReader.Documents.Common;
using MangaReader.Documents.Import;
using SharpCompress.Archives;

namespace MangaReader.Documents.Readers;

public sealed class ArchiveImageReader : IDocumentReader
{
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp", ".bmp", ".gif"
    };

    private readonly IArchive _archive;
    private readonly IReadOnlyList<IArchiveEntry> _imageEntries;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<int, PageSize> _sizeCache = new();
    private bool _disposed;

    public DocumentFormat Format { get; }
    public int PageCount => _imageEntries.Count;

    public ArchiveImageReader(string filePath, DocumentFormat format)
    {
        Format = format;
        _archive = ArchiveFactory.OpenArchive(filePath);
        _imageEntries = _archive.Entries
            .Where(IsValidImageEntry)
            .OrderBy(e => e.Key ?? string.Empty, NaturalStringComparer.Instance)
            .ToList();
    }

    private static bool IsValidImageEntry(IArchiveEntry entry)
    {
        if (entry.IsDirectory || string.IsNullOrWhiteSpace(entry.Key))
        {
            return false;
        }

        if (entry.Key.Contains("__MACOSX", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var fileName = Path.GetFileName(entry.Key);
        if (string.Equals(fileName, "Thumbs.db", StringComparison.OrdinalIgnoreCase) ||
            fileName.StartsWith("._", StringComparison.Ordinal))
        {
            return false;
        }

        var ext = Path.GetExtension(fileName);
        return SupportedExtensions.Contains(ext);
    }

    public async Task<PageSize> GetPageSizeAsync(int pageIndex, CancellationToken cancellationToken = default)
    {
        ValidateIndex(pageIndex);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_sizeCache.TryGetValue(pageIndex, out var cached))
            {
                return cached;
            }

            byte[] bytes = ReadEntryBytes(_imageEntries[pageIndex]);
            var size = ImageResizer.GetImageSize(bytes);
            _sizeCache[pageIndex] = size;
            return size;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<byte[]> RenderPageAsync(int pageIndex, int maxWidth, int maxHeight, CancellationToken cancellationToken = default)
    {
        ValidateIndex(pageIndex);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            byte[] bytes = ReadEntryBytes(_imageEntries[pageIndex]);
            if (maxWidth > 0 && maxHeight > 0)
            {
                return ImageResizer.ResizeToWebp(bytes, maxWidth, maxHeight, quality: 88);
            }

            return bytes;
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<byte[]> ExtractCoverAsync(int maxWidth, int maxHeight, CancellationToken cancellationToken = default)
    {
        if (_imageEntries.Count == 0)
        {
            return Task.FromResult(Array.Empty<byte>());
        }

        return RenderPageAsync(0, maxWidth, maxHeight, cancellationToken);
    }

    private static byte[] ReadEntryBytes(IArchiveEntry entry)
    {
        using var entryStream = entry.OpenEntryStream();
        using var ms = new MemoryStream();
        entryStream.CopyTo(ms);
        return ms.ToArray();
    }

    private void ValidateIndex(int pageIndex)
    {
        if (pageIndex < 0 || pageIndex >= _imageEntries.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(pageIndex), $"Índice fuera de rango: {pageIndex}");
        }
    }

    public ValueTask DisposeAsync()
    {
        if (!_disposed)
        {
            _disposed = true;
            _archive.Dispose();
            _gate.Dispose();
        }

        return ValueTask.CompletedTask;
    }
}
