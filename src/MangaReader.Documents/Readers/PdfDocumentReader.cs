using MangaReader.Core.Abstractions;
using MangaReader.Core.Enums;
using MangaReader.Documents.Import;
using PDFtoImage;

namespace MangaReader.Documents.Readers;

#pragma warning disable CA1416 // MangaReader está orientado a Windows 11; PDFtoImage es compatible con Windows.
public sealed class PdfDocumentReader : IDocumentReader
{
    private readonly byte[] _pdfBytes;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<int, PageSize> _sizeCache = new();
    private bool _disposed;

    public DocumentFormat Format => DocumentFormat.Pdf;
    public int PageCount { get; }

    public PdfDocumentReader(string filePath)
    {
        _pdfBytes = File.ReadAllBytes(filePath);
        PageCount = Conversion.GetPageCount(_pdfBytes);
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

            var pdfSize = Conversion.GetPageSize(_pdfBytes, pageIndex);
            var size = new PageSize((int)Math.Round(pdfSize.Width), (int)Math.Round(pdfSize.Height));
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
            var pdfSize = Conversion.GetPageSize(_pdfBytes, pageIndex);
            var (targetW, targetH) = (maxWidth > 0 && maxHeight > 0)
                ? ImageResizer.FitWithin((int)Math.Round(pdfSize.Width), (int)Math.Round(pdfSize.Height), maxWidth, maxHeight)
                : ((int)Math.Round(pdfSize.Width), (int)Math.Round(pdfSize.Height));

            var options = new RenderOptions
            {
                Width = targetW > 0 ? targetW : null,
                Height = targetH > 0 ? targetH : null
            };

            using var bitmap = Conversion.ToImage(_pdfBytes, pageIndex, options: options);
            return ImageResizer.ResizeBitmapToWebp(bitmap, targetW > 0 ? targetW : bitmap.Width, targetH > 0 ? targetH : bitmap.Height, quality: 88);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<byte[]> ExtractCoverAsync(int maxWidth, int maxHeight, CancellationToken cancellationToken = default)
    {
        if (PageCount == 0)
        {
            return Task.FromResult(Array.Empty<byte>());
        }

        return RenderPageAsync(0, maxWidth, maxHeight, cancellationToken);
    }

    private void ValidateIndex(int pageIndex)
    {
        if (pageIndex < 0 || pageIndex >= PageCount)
        {
            throw new ArgumentOutOfRangeException(nameof(pageIndex), $"Índice fuera de rango: {pageIndex}");
        }
    }

    public ValueTask DisposeAsync()
    {
        if (!_disposed)
        {
            _disposed = true;
            _gate.Dispose();
        }

        return ValueTask.CompletedTask;
    }
}
#pragma warning restore CA1416
