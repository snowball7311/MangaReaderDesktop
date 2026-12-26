using CommunityToolkit.Mvvm.ComponentModel;
using MangaReader.App.Services;
using MangaReader.Auth;
using MangaReader.Core.Abstractions;
using MangaReader.Core.Enums;
using Microsoft.UI.Xaml;

namespace MangaReader.App.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private const AuthProviderType MsProvider = (AuthProviderType)1;
    private const AuthProviderType GoogleProvider = (AuthProviderType)2;
    private readonly IPreferencesRepository _preferences;
    private readonly ThemeService _themeService;
    private readonly IAppPaths _appPaths;
    private readonly ProfileContext _profileContext;
    private readonly AuthService _authService;
    private readonly IProfileRegistryRepository _profileRegistry;
    private readonly IDatabaseEncryptionProvider _encryptionProvider;
    private readonly GoogleDriveSyncCoordinator _syncCoordinator;
    private readonly AppUpdateService _updateService;
    private AppUpdateInfo? _pendingUpdate;
    private bool _loading;

    /// <summary>0 = Seguir sistema, 1 = Claro, 2 = Oscuro.</summary>
    [ObservableProperty]
    public partial int SelectedThemeIndex { get; set; }

    [ObservableProperty]
    public partial bool IsRightToLeftDefault { get; set; } = true;

    [ObservableProperty]
    public partial bool IsDoublePageDefault { get; set; } = true;

    [ObservableProperty]
    public partial bool EnablePageTurnAnimation { get; set; } = true;

    [ObservableProperty]
    public partial bool AutoOpenNextVolume { get; set; }

    [ObservableProperty]
    public partial bool WarmFilterEnabled { get; set; }

    [ObservableProperty]
    public partial double WarmFilterIntensity { get; set; } = 30;

    [ObservableProperty]
    public partial double WarmFilterFadeMs { get; set; } = 250;

    [ObservableProperty]
    public partial string ManagedLibraryPath { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ProfileDisplayName { get; set; } = "Invitado";

    [ObservableProperty]
    public partial string ProfileEmail { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ProviderStatusText { get; set; } = "Modo invitado (sin sesión)";

    [ObservableProperty]
    public partial string AuthMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string PrivacyNoticeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsAuthenticated { get; set; }

    [ObservableProperty]
    public partial bool IsGoogleAuthenticated { get; set; }

    [ObservableProperty]
    public partial bool IsAuthBusy { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotSyncing))]
    public partial bool IsSyncing { get; set; }

    public bool IsNotSyncing => !IsSyncing;

    [ObservableProperty]
    public partial string LastSyncText { get; set; } = "Sin sincronizar aún";

    [ObservableProperty]
    public partial string SyncStatusText { get; set; } = string.Empty;

    public string AppVersionText => $"Versión instalada: v{AppUpdateService.CurrentVersionString}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotCheckingUpdate))]
    public partial bool IsCheckingUpdate { get; set; }

    public bool IsNotCheckingUpdate => !IsCheckingUpdate;

    [ObservableProperty]
    public partial bool IsUpdateAvailable { get; set; }

    [ObservableProperty]
    public partial double UpdateDownloadProgress { get; set; }

    [ObservableProperty]
    public partial bool IsDownloadingUpdate { get; set; }

    [ObservableProperty]
    public partial string UpdateStatusText { get; set; } = "Comprobá si hay una nueva versión en GitHub.";

    public SettingsViewModel(
        IPreferencesRepository preferences,
        ThemeService themeService,
        IAppPaths appPaths,
        ProfileContext profileContext,
        AuthService authService,
        IProfileRegistryRepository profileRegistry,
        IDatabaseEncryptionProvider encryptionProvider,
        GoogleDriveSyncCoordinator syncCoordinator,
        AppUpdateService updateService)
    {
        _preferences = preferences;
        _themeService = themeService;
        _appPaths = appPaths;
        _profileContext = profileContext;
        _authService = authService;
        _profileRegistry = profileRegistry;
        _encryptionProvider = encryptionProvider;
        _syncCoordinator = syncCoordinator;
        _updateService = updateService;
        ManagedLibraryPath = appPaths.DefaultManagedLibraryDirectory;
        PrivacyNoticeText = encryptionProvider.Description;
    }

    public async Task CheckForUpdatesAsync()
    {
        IsCheckingUpdate = true;
        IsUpdateAvailable = false;
        _pendingUpdate = null;
        UpdateStatusText = "Buscando actualizaciones en GitHub...";
        try
        {
            var (info, error) = await _updateService.CheckForUpdatesAsync();
            if (info is null)
            {
                UpdateStatusText = error ?? "No se pudo comprobar actualizaciones.";
                return;
            }

            if (info.IsUpdateAvailable)
            {
                _pendingUpdate = info;
                IsUpdateAvailable = true;
                UpdateStatusText = $"¡Nueva versión disponible: {info.TagName}!";
            }
            else
            {
                UpdateStatusText = $"Ya tenés la última versión (v{AppUpdateService.CurrentVersionString}).";
            }
        }
        finally
        {
            IsCheckingUpdate = false;
        }
    }

    public async Task<(bool InstalledStarted, string? Error)> InstallPendingUpdateAsync()
    {
        if (_pendingUpdate is null) return (false, "No hay actualización pendiente.");

        IsDownloadingUpdate = true;
        UpdateDownloadProgress = 0;
        UpdateStatusText = $"Descargando {_pendingUpdate.TagName}...";
        try
        {
            var progress = new Progress<double>(p => UpdateDownloadProgress = p);
            var (ok, error) = await _updateService.DownloadAndRunInstallerAsync(_pendingUpdate, progress);
            if (ok)
            {
                UpdateStatusText = "Iniciando instalador...";
                return (true, null);
            }

            UpdateStatusText = error ?? "No se pudo actualizar.";
            return (false, error);
        }
        finally
        {
            IsDownloadingUpdate = false;
        }
    }

    public async Task LoadAsync()
    {
        _loading = true;
        try
        {
            RefreshProfileFields();

            SelectedThemeIndex = _themeService.CurrentTheme switch
            {
                ElementTheme.Light => 1,
                ElementTheme.Dark => 2,
                _ => 0
            };
            IsRightToLeftDefault = !string.Equals(await _preferences.GetAsync(PreferenceKeys.ReadingDirection), "LTR", StringComparison.OrdinalIgnoreCase);
            IsDoublePageDefault = !string.Equals(await _preferences.GetAsync(PreferenceKeys.LayoutMode), "Single", StringComparison.OrdinalIgnoreCase);
            EnablePageTurnAnimation = !string.Equals(await _preferences.GetAsync(PreferenceKeys.PageTurnAnimation), "false", StringComparison.OrdinalIgnoreCase);
            AutoOpenNextVolume = string.Equals(await _preferences.GetAsync(PreferenceKeys.ContinuationMode), "Auto", StringComparison.OrdinalIgnoreCase);
            WarmFilterEnabled = _themeService.WarmFilterEnabled;
            WarmFilterIntensity = _themeService.WarmFilterIntensity;
            WarmFilterFadeMs = _themeService.WarmFilterFadeMs;

            string? savedLib = await _preferences.GetAsync(PreferenceKeys.ManagedLibraryPath);
            ManagedLibraryPath = string.IsNullOrWhiteSpace(savedLib)
                ? _appPaths.DefaultManagedLibraryDirectory
                : savedLib;
        }
        finally
        {
            _loading = false;
        }
    }

    public void RefreshProfileFields()
    {
        var profile = _profileContext.ActiveProfile;
        ProfileDisplayName = profile.DisplayName;
        ProfileEmail = string.IsNullOrWhiteSpace(profile.Email) ? "Sin correo vinculado" : profile.Email;
        IsAuthenticated = profile.IsAuthenticated;
        IsGoogleAuthenticated = profile.Provider == GoogleProvider;
        ProviderStatusText = profile.Provider switch
        {
            MsProvider => "Autenticado con cuenta Microsoft",
            GoogleProvider => "Autenticado con cuenta Google",
            _ => "Modo invitado (sin iniciar sesión)"
        };
        RefreshSyncFields();
    }

    public void RefreshSyncFields()
    {
        IsSyncing = _syncCoordinator.IsSyncing;
        if (_syncCoordinator.LastSyncUtc is { } last)
        {
            LastSyncText = $"Última sincronización: {last.ToLocalTime():dd/MM/yyyy HH:mm}";
        }
        else
        {
            LastSyncText = _syncCoordinator.HasPendingSync
                ? "Pendiente (sin conexión)"
                : "Sin sincronizar aún";
        }
        SyncStatusText = _syncCoordinator.LastStatusMessage ?? (IsGoogleAuthenticated
            ? "Tus estadísticas, progreso e historial se comparten con iOS."
            : "Iniciá sesión con Google para sincronizar con iOS.");
    }

    public async Task SyncNowAsync()
    {
        IsSyncing = true;
        SyncStatusText = "Sincronizando con Google Drive...";
        try
        {
            var (_, msg) = await _syncCoordinator.SyncNowAsync();
            SyncStatusText = msg;
            RefreshSyncFields();
        }
        finally
        {
            IsSyncing = false;
        }
    }

    public async Task SignInWithProviderAsync(AuthProviderType provider)
    {
        IsAuthBusy = true;
        AuthMessage = "Abriendo el navegador para verificar tu identidad...";
        try
        {
            var (succeeded, profile, error) = await _authService.SignInAsync(provider);
            if (!succeeded || profile is null)
            {
                AuthMessage = error ?? "No se pudo iniciar sesión.";
                return;
            }

            await _profileContext.SwitchToProfileAsync(profile);
            await _themeService.LoadAsync();
            await LoadAsync();
            if (provider == GoogleProvider)
            {
                var (_, syncMsg) = await _syncCoordinator.SyncNowAsync();
                AuthMessage = $"Sesión iniciada como {profile.DisplayName}. {syncMsg}";
            }
            else
            {
                AuthMessage = $"Sesión iniciada como {profile.DisplayName}. Los datos de invitado permanecen separados.";
            }
        }
        finally
        {
            IsAuthBusy = false;
        }
    }

    public async Task SignOutAsync()
    {
        IsAuthBusy = true;
        try
        {
            await _authService.SignOutAsync(_profileContext.ActiveProfile);
            await _profileContext.SwitchToGuestAsync();
            await _themeService.LoadAsync();
            await LoadAsync();
            AuthMessage = "Sesión cerrada. Volviste al perfil de invitado sin mezclar datos.";
        }
        finally
        {
            IsAuthBusy = false;
        }
    }

    public async Task SaveProfileDisplayNameAsync(string newName)
    {
        if (string.IsNullOrWhiteSpace(newName)) return;
        var active = _profileContext.ActiveProfile;
        active.DisplayName = newName.Trim();
        await _profileRegistry.UpdateDisplayNameAsync(active.Id, active.DisplayName);
        await _profileContext.SwitchToProfileAsync(active);
        RefreshProfileFields();
        AuthMessage = "Nombre del perfil actualizado.";
    }

    partial void OnSelectedThemeIndexChanged(int value)
    {
        if (_loading) return;
        var theme = value switch
        {
            1 => ElementTheme.Light,
            2 => ElementTheme.Dark,
            _ => ElementTheme.Default
        };
        _ = _themeService.SetThemeAsync(theme, animate: true);
    }

    partial void OnIsRightToLeftDefaultChanged(bool value)
    {
        if (_loading) return;
        _ = _preferences.SetAsync(PreferenceKeys.ReadingDirection, value ? "RTL" : "LTR", PreferenceScope.Global);
    }

    partial void OnIsDoublePageDefaultChanged(bool value)
    {
        if (_loading) return;
        _ = _preferences.SetAsync(PreferenceKeys.LayoutMode, value ? "Double" : "Single", PreferenceScope.Global);
    }

    partial void OnEnablePageTurnAnimationChanged(bool value)
    {
        if (_loading) return;
        _ = _preferences.SetAsync(PreferenceKeys.PageTurnAnimation, value ? "true" : "false", PreferenceScope.Global);
    }

    partial void OnAutoOpenNextVolumeChanged(bool value)
    {
        if (_loading) return;
        _ = _preferences.SetAsync(PreferenceKeys.ContinuationMode, value ? "Auto" : "Ask", PreferenceScope.Global);
    }

    partial void OnWarmFilterEnabledChanged(bool value)
    {
        if (_loading) return;
        _ = _themeService.SetWarmFilterAsync(value, WarmFilterIntensity);
    }

    partial void OnWarmFilterIntensityChanged(double value)
    {
        if (_loading) return;
        _ = _themeService.SetWarmFilterAsync(WarmFilterEnabled, value);
    }

    partial void OnWarmFilterFadeMsChanged(double value)
    {
        if (_loading) return;
        _ = _themeService.SetWarmFilterFadeMsAsync((int)Math.Round(value));
    }

    public async Task SetManagedLibraryPathAsync(string folderPath)
    {
        ManagedLibraryPath = folderPath;
        await _preferences.SetAsync(PreferenceKeys.ManagedLibraryPath, folderPath, PreferenceScope.DeviceLocal);
    }
}
