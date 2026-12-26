using System.Security.Cryptography;
using System.Text;
using MangaReader.Auth.Providers;
using MangaReader.Core.Abstractions;
using MangaReader.Core.Enums;
using MangaReader.Core.Models;

namespace MangaReader.Auth;

public sealed class AuthService
{
    private const AuthProviderType MsProvider = (AuthProviderType)1;
    private const AuthProviderType GoogleProvider = (AuthProviderType)2;

    private readonly IProfileRegistryRepository _profileRegistry;
    private readonly ITokenStore _tokenStore;
    private readonly Dictionary<AuthProviderType, IAuthProvider> _providers;

    public AuthService(
        IProfileRegistryRepository profileRegistry,
        ITokenStore tokenStore,
        string authConfigPath)
    {
        _profileRegistry = profileRegistry;
        _tokenStore = tokenStore;
        _providers = new Dictionary<AuthProviderType, IAuthProvider>
        {
            [MsProvider] = new OAuthPkceProvider(
                MsProvider,
                "Microsoft",
                requireGuidClientId: true,
                authConfigPath,
                c => c.Microsoft),
            [GoogleProvider] = new OAuthPkceProvider(
                GoogleProvider,
                "Google",
                requireGuidClientId: false,
                authConfigPath,
                c => c.Google)
        };
    }

    public async Task<(bool Succeeded, UserProfile? Profile, string? ErrorMessage)> SignInAsync(
        AuthProviderType providerType,
        CancellationToken cancellationToken = default)
    {
        if (!_providers.TryGetValue(providerType, out var provider))
        {
            return (false, null, "Proveedor de autenticación no soportado.");
        }

        var result = await provider.SignInAsync(cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded || result.Tokens is null)
        {
            return (false, null, result.ErrorMessage ?? "No se pudo completar el inicio de sesión.");
        }

        var existing = await _profileRegistry.FindByProviderSubjectAsync(providerType, result.Tokens.SubjectId, cancellationToken)
            .ConfigureAwait(false);

        UserProfile profile;
        if (existing is not null)
        {
            existing.DisplayName = string.IsNullOrWhiteSpace(result.Tokens.DisplayName) ? existing.DisplayName : result.Tokens.DisplayName;
            existing.Email = result.Tokens.Email;
            existing.LastUsedAtUtc = DateTimeOffset.UtcNow;
            await _profileRegistry.UpsertProfileAsync(existing, cancellationToken).ConfigureAwait(false);
            profile = existing;
        }
        else
        {
            string folderHash = ComputeStableFolderName(providerType, result.Tokens.SubjectId);
            profile = new UserProfile
            {
                Id = Guid.NewGuid(),
                Provider = providerType,
                ExternalSubjectId = result.Tokens.SubjectId,
                DisplayName = result.Tokens.DisplayName,
                Email = result.Tokens.Email,
                StorageFolderName = folderHash,
                CreatedAtUtc = DateTimeOffset.UtcNow,
                LastUsedAtUtc = DateTimeOffset.UtcNow
            };
            await _profileRegistry.UpsertProfileAsync(profile, cancellationToken).ConfigureAwait(false);
        }

        await _tokenStore.SaveAsync(profile.Id, result.Tokens, cancellationToken).ConfigureAwait(false);
        return (true, profile, null);
    }

    public async Task SignOutAsync(UserProfile activeProfile, CancellationToken cancellationToken = default)
    {
        if (activeProfile.IsAuthenticated)
        {
            await _tokenStore.DeleteAsync(activeProfile.Id, cancellationToken).ConfigureAwait(false);
        }
    }

    public static string ComputeStableFolderName(AuthProviderType provider, string subjectId)
    {
        string raw = string.Concat(provider.ToString(), "_", subjectId);
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return string.Concat(provider.ToString().ToLowerInvariant(), "_", Convert.ToHexString(hash)[..16].ToLowerInvariant());
    }
}
