using MangaReader.Core.Enums;

namespace MangaReader.Core.Models;

public sealed class UserProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public AuthProviderType Provider { get; set; } = AuthProviderType.Guest;
    public string ExternalSubjectId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = "Invitado";
    public string Email { get; set; } = string.Empty;
    public string Bio { get; set; } = string.Empty;
    public string? AvatarPath { get; set; }
    public string StorageFolderName { get; set; } = "guest";
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastUsedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public bool IsAuthenticated => Provider != AuthProviderType.Guest;
}

public sealed class AuthSessionTokens
{
    public AuthProviderType Provider { get; set; }
    public string SubjectId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string AccessToken { get; set; } = string.Empty;
    public string? RefreshToken { get; set; }
    public DateTimeOffset? ExpiresAtUtc { get; set; }
}

public sealed class ReadingSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid VolumeId { get; set; }
    public DateTimeOffset StartedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastHeartbeatUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? EndedAtUtc { get; set; }
    public long ActiveSeconds { get; set; }
    public ReadingSessionEndReason EndReason { get; set; } = ReadingSessionEndReason.Active;
}

public sealed record SeriesReadingStat(
    Guid SeriesId,
    string SeriesTitle,
    string? CollectionName,
    long TotalSeconds,
    int SessionCount);

public sealed record CollectionReadingStat(
    Guid? CollectionId,
    string CollectionName,
    long TotalSeconds,
    int SeriesCount);

public sealed record ReadingHistoryItem(
    Guid SessionId,
    Guid VolumeId,
    string SeriesTitle,
    string VolumeLabel,
    string? CollectionName,
    DateTimeOffset StartedAtUtc,
    long ActiveSeconds,
    ReadingSessionEndReason EndReason);

public sealed record ReadingStatsSummary(
    long TotalActiveSeconds,
    int TotalSessions,
    IReadOnlyList<SeriesReadingStat> BySeries,
    IReadOnlyList<CollectionReadingStat> ByCollection,
    IReadOnlyList<ReadingHistoryItem> RecentHistory);
