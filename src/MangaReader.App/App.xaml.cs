using System.Runtime.InteropServices;
using MangaReader.App.Services;
using MangaReader.App.ViewModels;
using MangaReader.Auth;
using MangaReader.Auth.Security;
using MangaReader.Core.Abstractions;
using MangaReader.Data.Database;
using MangaReader.Data.Repositories;
using MangaReader.Documents.Import;
using MangaReader.Documents.Readers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;

namespace MangaReader.App;

public partial class App : Application
{
    public Window MainWindowInstance { get; private set; } = null!;

    public IServiceProvider Services { get; }

    public App()
    {
        try
        {
            InitializeComponent();
            Services = ConfigureServices();
            UnhandledException += App_UnhandledException;
            AppDomain.CurrentDomain.UnhandledException += (_, args) =>
                LogAndShowFatal(args.ExceptionObject as Exception, "AppDomain.UnhandledException");
            TaskScheduler.UnobservedTaskException += (_, args) =>
                LogFatal(args.Exception, "TaskScheduler.UnobservedTaskException");
        }
        catch (Exception ex)
        {
            LogAndShowFatal(ex, "App constructor");
            throw;
        }
    }

    public static new App Current => (App)Application.Current;

    private static ServiceProvider ConfigureServices()
    {
        var services = new ServiceCollection();

        services.AddSingleton<LocalAppPaths>();
        services.AddSingleton<IAppPaths>(sp => sp.GetRequiredService<LocalAppPaths>());
        services.AddSingleton(sp => new ProfileConnectionAccessor(sp.GetRequiredService<LocalAppPaths>().GuestDatabasePath));
        services.AddSingleton<IProfileRegistryRepository>(sp =>
            new ProfileRegistryRepository(sp.GetRequiredService<LocalAppPaths>().RegistryDatabasePath));
        services.AddSingleton<ITokenStore>(sp =>
            new DpapiTokenStore(sp.GetRequiredService<LocalAppPaths>().AuthTokensDirectory));
        services.AddSingleton<IDatabaseEncryptionProvider, UnencryptedDatabaseNoticeProvider>();
        services.AddSingleton(sp =>
            new AuthService(
                sp.GetRequiredService<IProfileRegistryRepository>(),
                sp.GetRequiredService<ITokenStore>(),
                sp.GetRequiredService<LocalAppPaths>().AuthConfigPath));

        services.AddSingleton<ILibraryRepository>(sp => new LibraryRepository(sp.GetRequiredService<ProfileConnectionAccessor>()));
        services.AddSingleton<IProgressRepository>(sp => new ProgressRepository(sp.GetRequiredService<ProfileConnectionAccessor>()));
        services.AddSingleton<IPreferencesRepository>(sp => new PreferencesRepository(sp.GetRequiredService<ProfileConnectionAccessor>()));
        services.AddSingleton<IReadingStatsRepository>(sp => new ReadingStatsRepository(sp.GetRequiredService<ProfileConnectionAccessor>()));

        services.AddSingleton<ProfileContext>();
        services.AddSingleton<StarredPagesService>();
        services.AddSingleton<GoogleDriveSyncCoordinator>();
        services.AddSingleton<ReadingActivityMonitor>();
        services.AddSingleton<IDocumentReaderFactory, DocumentReaderFactory>();
        services.AddSingleton<LibraryImportService>();
        services.AddSingleton<ThemeService>();
        services.AddSingleton<AppUpdateService>();

        services.AddSingleton<MainViewModel>();
        services.AddTransient<HomeViewModel>();
        services.AddTransient<LibraryViewModel>();
        services.AddTransient<ImportViewModel>();
        services.AddTransient<SettingsViewModel>();
        services.AddTransient<ReaderViewModel>();
        services.AddTransient<StatsViewModel>();
        services.AddTransient<ProfileViewModel>();

        return services.BuildServiceProvider();
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            var profileContext = Services.GetRequiredService<ProfileContext>();
            await profileContext.InitializeAsync();

            var themeService = Services.GetRequiredService<ThemeService>();
            await themeService.LoadAsync();

            MainWindowInstance = new MainWindow(Services.GetRequiredService<MainViewModel>(), themeService);
            MainWindowInstance.Activate();

            var syncCoordinator = Services.GetRequiredService<GoogleDriveSyncCoordinator>();
            if (profileContext.ActiveProfile.Provider == (MangaReader.Core.Enums.AuthProviderType)2)
            {
                _ = Task.Run(() => syncCoordinator.SyncNowAsync());
            }
        }
        catch (Exception ex)
        {
            LogAndShowFatal(ex, "OnLaunched");
        }
    }

    private void App_UnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        LogAndShowFatal(e.Exception, $"UI.UnhandledException: {e.Message}");
    }

    private static void LogFatal(Exception? ex, string context)
    {
        try
        {
            string appData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MangaReader");
            string logsDir = Path.Combine(appData, "logs");
            Directory.CreateDirectory(logsDir);
            string logFile = Path.Combine(logsDir, "error.log");
            string entry = $"[{DateTimeOffset.UtcNow:O}] [{context}]{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}";
            File.AppendAllText(logFile, entry);
        }
        catch
        {
        }
    }

    private static void LogAndShowFatal(Exception? ex, string context)
    {
        LogFatal(ex, context);
        try
        {
            string message = $"{context}\n\n{ex?.Message}\n\n(Detalle guardado en %LOCALAPPDATA%\\MangaReader\\logs\\error.log)";
            _ = MessageBoxW(IntPtr.Zero, message, "Error al iniciar MangaReader", 0x00000010);
        }
        catch
        {
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string lpText, string lpCaption, uint uType);
}
