using MangaReader.Core.Abstractions;
using MangaReader.Core.Enums;
using MangaReader.Core.Models;
using MangaReader.Data.Database;
using Microsoft.Data.Sqlite;

namespace MangaReader.App.Services;

public sealed class ProfileContext
{
    private const AuthProviderType MsProvider = (AuthProviderType)1;
    private const AuthProviderType GoogleProvider = (AuthProviderType)2;

    private readonly LocalAppPaths _paths;
    private readonly IProfileRegistryRepository _profileRegistry;
    private readonly ITokenStore _tokenStore;
    private readonly ProfileConnectionAccessor _connectionAccessor;
    private readonly IReadingStatsRepository _statsRepository;

    public UserProfile ActiveProfile { get; private set; } = new();
    public event Action<UserProfile>? ActiveProfileChanged;

    public ProfileContext(
        LocalAppPaths paths,
        IProfileRegistryRepository profileRegistry,
        ITokenStore tokenStore,
        ProfileConnectionAccessor connectionAccessor,
        IReadingStatsRepository statsRepository)
    {
        _paths = paths;
        _profileRegistry = profileRegistry;
        _tokenStore = tokenStore;
        _connectionAccessor = connectionAccessor;
        _statsRepository = statsRepository;
    }

    public async Task InitializeAsync()
    {
        await DatabaseMigrationService.MigrateLegacyDatabaseToGuestIfNeededAsync(
            _paths.LegacyDatabasePath,
            _paths.GuestDatabasePath);

        var guest = await _profileRegistry.GetOrCreateGuestProfileAsync();

        var profiles = await _profileRegistry.GetProfilesAsync();
        foreach (var candidate in profiles
                     .Where(p => p.IsAuthenticated)
                     .OrderByDescending(p => p.LastUsedAtUtc))
        {
            var tokens = await _tokenStore.LoadAsync(candidate.Id);
            if (tokens is not null)
            {
                await SwitchToProfileAsync(candidate);
                return;
            }
        }

        await SwitchToProfileAsync(guest);
    }

    public async Task SwitchToProfileAsync(UserProfile profile)
    {
        SqliteConnection.ClearAllPools();

        string dbPath = _paths.GetProfileDatabasePath(profile.StorageFolderName);
        _connectionAccessor.SwitchDatabase(dbPath);

        var initializer = new SchemaInitializer(_connectionAccessor.CurrentFactory);
        await initializer.InitializeAsync();
        await _statsRepository.RecoverInterruptedSessionsAsync();

        profile.LastUsedAtUtc = DateTimeOffset.UtcNow;
        await _profileRegistry.UpsertProfileAsync(profile);

        ActiveProfile = profile;
        ActiveProfileChanged?.Invoke(profile);
    }

    public void NotifyProfileUpdated(UserProfile profile)
    {
        ActiveProfile = profile;
        ActiveProfileChanged?.Invoke(profile);
    }

    public async Task SwitchToGuestAsync()
    {
        var guest = await _profileRegistry.GetOrCreateGuestProfileAsync();
        await SwitchToProfileAsync(guest);
    }

    public string ProviderBadgeText => ActiveProfile.Provider switch
    {
        MsProvider => "Microsoft",
        GoogleProvider => "Google",
        _ => "Invitado"
    };
}
