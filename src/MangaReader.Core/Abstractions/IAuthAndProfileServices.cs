using MangaReader.Core.Enums;
using MangaReader.Core.Models;

namespace MangaReader.Core.Abstractions;

public sealed record AuthResult(
    bool Succeeded,
    AuthSessionTokens? Tokens = null,
    string? ErrorMessage = null);

public interface IAuthProvider
{
    AuthProviderType ProviderType { get; }
    Task<AuthResult> SignInAsync(CancellationToken cancellationToken = default);
}

public interface ITokenStore
{
    Task SaveAsync(Guid profileId, AuthSessionTokens tokens, CancellationToken cancellationToken = default);
    Task<AuthSessionTokens?> LoadAsync(Guid profileId, CancellationToken cancellationToken = default);
    Task DeleteAsync(Guid profileId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Contrato preparatorio para cifrado futuro de bases de datos SQLite (ej. SQLCipher).
/// </summary>
public interface IDatabaseEncryptionProvider
{
    bool IsEncryptionEnabled { get; }
    string Description { get; }
}

public interface IProfileRegistryRepository
{
    Task<UserProfile> GetOrCreateGuestProfileAsync(CancellationToken cancellationToken = default);
    Task<UserProfile?> FindByProviderSubjectAsync(AuthProviderType provider, string externalSubjectId, CancellationToken cancellationToken = default);
    Task UpsertProfileAsync(UserProfile profile, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<UserProfile>> GetProfilesAsync(CancellationToken cancellationToken = default);
    Task UpdateDisplayNameAsync(Guid profileId, string displayName, CancellationToken cancellationToken = default);
    Task UpdateProfileDetailsAsync(Guid profileId, string displayName, string bio, string? avatarPath, CancellationToken cancellationToken = default);
}

public interface IReadingStatsRepository
{
    Task StartSessionAsync(ReadingSession session, CancellationToken cancellationToken = default);
    Task UpdateSessionHeartbeatAsync(Guid sessionId, long activeSeconds, DateTimeOffset heartbeatUtc, CancellationToken cancellationToken = default);
    Task EndSessionAsync(Guid sessionId, long activeSeconds, DateTimeOffset endedAtUtc, ReadingSessionEndReason reason, CancellationToken cancellationToken = default);
    Task<int> RecoverInterruptedSessionsAsync(CancellationToken cancellationToken = default);
    Task<ReadingStatsSummary> GetStatsSummaryAsync(int historyLimit = 50, CancellationToken cancellationToken = default);
}
