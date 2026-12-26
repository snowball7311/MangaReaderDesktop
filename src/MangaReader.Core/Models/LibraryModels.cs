using MangaReader.Core.Enums;
using MangaReader.Core.Sync;

namespace MangaReader.Core.Models;

public sealed class Collection : ISyncableEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public Guid? ParentCollectionId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DeletedAtUtc { get; set; }
    public string LastModifiedByDeviceId { get; set; } = string.Empty;
    public long SyncVersion { get; set; }
}

public sealed class Series : ISyncableEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = string.Empty;
    public Guid? CollectionId { get; set; }
    public ReadingDirection DefaultDirection { get; set; } = ReadingDirection.RightToLeft;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DeletedAtUtc { get; set; }
    public string LastModifiedByDeviceId { get; set; } = string.Empty;
    public long SyncVersion { get; set; }
}

public sealed class Volume : ISyncableEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SeriesId { get; set; }
    public string Title { get; set; } = string.Empty;
    public double DisplayOrder { get; set; }
    public string VolumeLabel { get; set; } = string.Empty;

    /// <summary>Ruta local absoluta al archivo original. No se sincroniza entre dispositivos.</summary>
    public string FilePath { get; set; } = string.Empty;

    /// <summary>Hash SHA-256 usado para detectar duplicados exactos y emparejar tomos en sincronización.</summary>
    public string FileHash { get; set; } = string.Empty;

    /// <summary>Hash SHA-256 normalizado de la secuencia ordenada de hashes de páginas.</summary>
    public string ContentHash { get; set; } = string.Empty;

    /// <summary>Array JSON con el SHA-256 individual de cada página en orden de lectura.</summary>
    public string? PageHashesJson { get; set; }

    /// <summary>Array JSON con huellas perceptuales dHash (64 bits hex) de páginas muestreadas.</summary>
    public string? PerceptualHashesJson { get; set; }

    public DocumentFormat Format { get; set; } = DocumentFormat.Unknown;
    public int PageCount { get; set; }
    public bool NeedsOrderReview { get; set; }
    public bool IsMissing { get; set; }
    public string? CoverPath { get; set; }
    public string? ThumbnailPath { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DeletedAtUtc { get; set; }
    public string LastModifiedByDeviceId { get; set; } = string.Empty;
    public long SyncVersion { get; set; }
}
