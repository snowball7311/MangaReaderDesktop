using MangaReader.Core.Enums;

namespace MangaReader.Core.Abstractions;

public readonly record struct PageSize(int Width, int Height)
{
    public bool IsLandscape => Width > Height && Height > 0;
}

public interface IDocumentReader : IAsyncDisposable
{
    DocumentFormat Format { get; }
    int PageCount { get; }
    Task<PageSize> GetPageSizeAsync(int pageIndex, CancellationToken cancellationToken = default);
    Task<byte[]> RenderPageAsync(int pageIndex, int maxWidth, int maxHeight, CancellationToken cancellationToken = default);
    Task<byte[]> ExtractCoverAsync(int maxWidth, int maxHeight, CancellationToken cancellationToken = default);
}

public interface IDocumentReaderFactory
{
    Task<IDocumentReader> OpenAsync(string filePath, CancellationToken cancellationToken = default);
    Task<DocumentFormat> DetectFormatAsync(string filePath, CancellationToken cancellationToken = default);
}

public interface IAppPaths
{
    string AppDataRoot { get; }
    string DatabasePath { get; }
    string CoversDirectory { get; }
    string ThumbnailsDirectory { get; }
    string DefaultManagedLibraryDirectory { get; }
}
