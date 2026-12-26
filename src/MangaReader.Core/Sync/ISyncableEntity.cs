namespace MangaReader.Core.Sync;

/// <summary>
/// Contrato base para entidades preparadas para sincronización futura entre dispositivos.
/// En la v1 la aplicación opera 100 % local y estos metadatos se mantienen de forma local.
/// </summary>
public interface ISyncableEntity
{
    Guid Id { get; set; }
    DateTimeOffset UpdatedAtUtc { get; set; }
    DateTimeOffset? DeletedAtUtc { get; set; }
    string LastModifiedByDeviceId { get; set; }
    long SyncVersion { get; set; }
}

public enum ConflictResolutionStrategy
{
    LastWriteWins = 0,
    HighestPageWins = 1
}

public interface ISyncProvider
{
    string ProviderName { get; }
    Task<bool> IsConfiguredAsync(CancellationToken cancellationToken = default);
}
