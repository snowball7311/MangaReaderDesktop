using MangaReader.Core.Abstractions;

namespace MangaReader.App.Services;

public sealed class LocalAppPaths : IAppPaths
{
    public LocalAppPaths()
    {
        AppDataRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MangaReader");

        LegacyDatabasePath = Path.Combine(AppDataRoot, "mangareader.db");
        RegistryDatabasePath = Path.Combine(AppDataRoot, "app.db");
        ProfilesRootDirectory = Path.Combine(AppDataRoot, "profiles");
        GuestDatabasePath = GetProfileDatabasePath("guest");
        DatabasePath = GuestDatabasePath;

        CoversDirectory = Path.Combine(AppDataRoot, "Covers");
        ThumbnailsDirectory = Path.Combine(AppDataRoot, "Thumbnails");
        DefaultManagedLibraryDirectory = Path.Combine(AppDataRoot, "Library");
        AuthTokensDirectory = Path.Combine(AppDataRoot, "auth");
        AuthConfigPath = Path.Combine(AppDataRoot, "auth.config.json");

        Directory.CreateDirectory(AppDataRoot);
        Directory.CreateDirectory(ProfilesRootDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(GuestDatabasePath)!);
        Directory.CreateDirectory(CoversDirectory);
        Directory.CreateDirectory(ThumbnailsDirectory);
        Directory.CreateDirectory(DefaultManagedLibraryDirectory);
        Directory.CreateDirectory(AuthTokensDirectory);
    }

    public string AppDataRoot { get; }
    public string DatabasePath { get; }
    public string LegacyDatabasePath { get; }
    public string RegistryDatabasePath { get; }
    public string ProfilesRootDirectory { get; }
    public string GuestDatabasePath { get; }
    public string CoversDirectory { get; }
    public string ThumbnailsDirectory { get; }
    public string DefaultManagedLibraryDirectory { get; }
    public string AuthTokensDirectory { get; }
    public string AuthConfigPath { get; }

    public string GetProfileDatabasePath(string profileFolderName)
    {
        string folder = Path.Combine(ProfilesRootDirectory, profileFolderName);
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, "mangareader.db");
    }
}
