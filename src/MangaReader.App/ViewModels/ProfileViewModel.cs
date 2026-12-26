using CommunityToolkit.Mvvm.ComponentModel;
using MangaReader.App.Services;
using MangaReader.Core.Abstractions;
using MangaReader.Core.Enums;
using Microsoft.UI.Xaml.Media.Imaging;

namespace MangaReader.App.ViewModels;

public sealed partial class ProfileViewModel : ObservableObject
{
    private const AuthProviderType MsProvider = (AuthProviderType)1;
    private const AuthProviderType GoogleProvider = (AuthProviderType)2;

    private readonly ProfileContext _profileContext;
    private readonly IProfileRegistryRepository _profileRegistry;
    private readonly LocalAppPaths _paths;

    [ObservableProperty]
    public partial string DisplayName { get; set; } = "Invitado";

    [ObservableProperty]
    public partial string Bio { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EmailText { get; set; } = "Sin correo vinculado";

    [ObservableProperty]
    public partial string ProviderBadgeText { get; set; } = "Invitado";

    [ObservableProperty]
    public partial string AvatarInitial { get; set; } = "I";

    [ObservableProperty]
    public partial BitmapImage? AvatarImage { get; set; }

    [ObservableProperty]
    public partial bool HasCustomAvatar { get; set; }

    [ObservableProperty]
    public partial string StatusMessage { get; set; } = string.Empty;

    private string? _pendingAvatarPath;

    public ProfileViewModel(
        ProfileContext profileContext,
        IProfileRegistryRepository profileRegistry,
        LocalAppPaths paths)
    {
        _profileContext = profileContext;
        _profileRegistry = profileRegistry;
        _paths = paths;
    }

    public async Task LoadAsync()
    {
        var profile = _profileContext.ActiveProfile;
        DisplayName = profile.DisplayName;
        Bio = profile.Bio ?? string.Empty;
        EmailText = string.IsNullOrWhiteSpace(profile.Email) ? "Sin correo vinculado" : profile.Email;
        ProviderBadgeText = profile.Provider switch
        {
            MsProvider => "Cuenta Microsoft",
            GoogleProvider => "Cuenta Google",
            _ => "Perfil invitado"
        };
        AvatarInitial = string.IsNullOrWhiteSpace(DisplayName) ? "I" : DisplayName.Trim()[0..1].ToUpperInvariant();
        _pendingAvatarPath = profile.AvatarPath;
        StatusMessage = string.Empty;

        await LoadAvatarPreviewAsync(_pendingAvatarPath);
    }

    public async Task SetAvatarFromFileAsync(string sourceFilePath)
    {
        if (string.IsNullOrWhiteSpace(sourceFilePath) || !File.Exists(sourceFilePath))
        {
            return;
        }

        var profile = _profileContext.ActiveProfile;
        string profileDir = Path.GetDirectoryName(_paths.GetProfileDatabasePath(profile.StorageFolderName))!;
        Directory.CreateDirectory(profileDir);

        string ext = Path.GetExtension(sourceFilePath);
        if (string.IsNullOrWhiteSpace(ext)) ext = ".png";

        // Guardamos con nombre único para evitar caché visual y no tocar la imagen original.
        string destPath = Path.Combine(profileDir, $"avatar_{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}{ext}");
        File.Copy(sourceFilePath, destPath, overwrite: true);

        _pendingAvatarPath = destPath;
        await LoadAvatarPreviewAsync(destPath);
        StatusMessage = "Vista previa actualizada. Tocá «Guardar cambios» para aplicar.";
    }

    public void ClearAvatar()
    {
        _pendingAvatarPath = null;
        AvatarImage = null;
        HasCustomAvatar = false;
        StatusMessage = "Foto quitada. Tocá «Guardar cambios» para confirmar.";
    }

    public async Task SaveAsync()
    {
        string cleanName = string.IsNullOrWhiteSpace(DisplayName) ? "Invitado" : DisplayName.Trim();
        string cleanBio = (Bio ?? string.Empty).Trim();

        var profile = _profileContext.ActiveProfile;
        profile.DisplayName = cleanName;
        profile.Bio = cleanBio;
        profile.AvatarPath = _pendingAvatarPath;

        await _profileRegistry.UpdateProfileDetailsAsync(profile.Id, cleanName, cleanBio, _pendingAvatarPath);
        await _profileContext.SwitchToProfileAsync(profile);

        AvatarInitial = cleanName[0..1].ToUpperInvariant();
        StatusMessage = "Perfil actualizado correctamente.";
    }

    private async Task LoadAvatarPreviewAsync(string? filePath)
    {
        if (!string.IsNullOrWhiteSpace(filePath) && File.Exists(filePath))
        {
            AvatarImage = await ReaderViewModel.LoadCoverBitmapFromFileAsync(filePath);
            HasCustomAvatar = true;
        }
        else
        {
            AvatarImage = null;
            HasCustomAvatar = false;
        }
    }
}
