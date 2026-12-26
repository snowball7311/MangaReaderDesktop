using MangaReader.Core.Abstractions;
using MangaReader.Core.Enums;

namespace MangaReader.Documents.Readers;

/// <summary>
/// Detecta el formato real de un documento por firma de bytes (magic bytes) y abre
/// el lector correspondiente (CBZ, CBR o PDF).
/// </summary>
public sealed class DocumentReaderFactory : IDocumentReaderFactory
{
    public async Task<DocumentFormat> DetectFormatAsync(string filePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException("El archivo no está disponible en la ruta especificada.", filePath);
        }

        byte[] header = new byte[8];
        await using var stream = File.OpenRead(filePath);
        int read = await stream.ReadAsync(header.AsMemory(0, header.Length), cancellationToken).ConfigureAwait(false);

        if (read >= 4 && header[0] == 0x25 && header[1] == 0x50 && header[2] == 0x44 && header[3] == 0x46)
        {
            return DocumentFormat.Pdf; // %PDF
        }

        if (read >= 4 && header[0] == 0x50 && header[1] == 0x4B && (header[2] == 0x03 || header[2] == 0x05 || header[2] == 0x07))
        {
            return DocumentFormat.Cbz; // PK..
        }

        if (read >= 6 && header[0] == 0x52 && header[1] == 0x61 && header[2] == 0x72 && header[3] == 0x21 && header[4] == 0x1A && header[5] == 0x07)
        {
            return DocumentFormat.Cbr; // Rar!..
        }

        return DocumentFormat.Unknown;
    }

    public async Task<IDocumentReader> OpenAsync(string filePath, CancellationToken cancellationToken = default)
    {
        var format = await DetectFormatAsync(filePath, cancellationToken).ConfigureAwait(false);

        return format switch
        {
            DocumentFormat.Cbz => await Task.Run<IDocumentReader>(() => new ArchiveImageReader(filePath, DocumentFormat.Cbz), cancellationToken).ConfigureAwait(false),
            DocumentFormat.Cbr => await Task.Run<IDocumentReader>(() => new ArchiveImageReader(filePath, DocumentFormat.Cbr), cancellationToken).ConfigureAwait(false),
            DocumentFormat.Pdf => await Task.Run<IDocumentReader>(() => new PdfDocumentReader(filePath), cancellationToken).ConfigureAwait(false),
            _ => throw new NotSupportedException($"Formato de archivo no compatible o dañado: {filePath}")
        };
    }
}
