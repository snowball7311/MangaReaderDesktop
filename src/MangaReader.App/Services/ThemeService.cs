using MangaReader.Core.Abstractions;
using MangaReader.Core.Enums;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.UI.ViewManagement;

namespace MangaReader.App.Services;

public sealed class ThemeService
{
    private readonly IPreferencesRepository _preferences;
    private readonly UISettings _uiSettings = new();
    private FrameworkElement? _rootElement;
    private UIElement? _fadeOverlay;
    private UIElement? _warmFilterOverlay;
    private Storyboard? _warmStoryboard;
    private bool _isInReader;

    public ElementTheme CurrentTheme { get; private set; } = ElementTheme.Default;
    public bool WarmFilterEnabled { get; private set; }
    public double WarmFilterIntensity { get; private set; } = 30;
    public int WarmFilterFadeMs { get; private set; } = 250;

    public double TargetWarmOpacity => (_isInReader && WarmFilterEnabled)
        ? Math.Clamp(WarmFilterIntensity / 100.0, 0.0, 1.0) * 0.42
        : 0.0;

    public event Action? WarmFilterChanged;

    public ThemeService(IPreferencesRepository preferences)
    {
        _preferences = preferences;
    }

    public void Attach(FrameworkElement rootElement, UIElement? fadeOverlay = null, UIElement? warmFilterOverlay = null)
    {
        _rootElement = rootElement;
        _fadeOverlay = fadeOverlay;
        _warmFilterOverlay = warmFilterOverlay;
        _rootElement.RequestedTheme = CurrentTheme;
        ApplyWarmFilterVisual(animate: false);
    }

    public async Task LoadAsync()
    {
        string? saved = await _preferences.GetAsync(PreferenceKeys.Theme);
        CurrentTheme = saved switch
        {
            "Light" => ElementTheme.Light,
            "Dark" => ElementTheme.Dark,
            _ => ElementTheme.Default
        };

        WarmFilterEnabled = string.Equals(await _preferences.GetAsync(PreferenceKeys.WarmFilterEnabled), "true", StringComparison.OrdinalIgnoreCase);

        if (double.TryParse(await _preferences.GetAsync(PreferenceKeys.WarmFilterIntensity), out double level))
        {
            WarmFilterIntensity = Math.Clamp(level, 0, 100);
        }

        if (int.TryParse(await _preferences.GetAsync(PreferenceKeys.WarmFilterFadeMs), out int fadeMs))
        {
            WarmFilterFadeMs = Math.Clamp(fadeMs, 0, 1000);
        }

        if (_rootElement is not null)
        {
            _rootElement.RequestedTheme = CurrentTheme;
        }

        ApplyWarmFilterVisual(animate: false);
    }

    /// <summary>
    /// Controla si el usuario está dentro del lector: el filtro cálido se activa con fade
    /// solo al leer y se desactiva con fade al salir (conservando la preferencia guardada).
    /// </summary>
    public void SetReaderActive(bool isInReader)
    {
        if (_isInReader == isInReader)
        {
            return;
        }

        _isInReader = isInReader;
        ApplyWarmFilterVisual(animate: true);
    }

    public async Task SetWarmFilterAsync(bool enabled, double intensity)
    {
        WarmFilterEnabled = enabled;
        WarmFilterIntensity = Math.Clamp(intensity, 0, 100);
        ApplyWarmFilterVisual(animate: true);
        WarmFilterChanged?.Invoke();

        await _preferences.SetAsync(PreferenceKeys.WarmFilterEnabled, enabled ? "true" : "false", PreferenceScope.Global);
        await _preferences.SetAsync(PreferenceKeys.WarmFilterIntensity, Math.Round(WarmFilterIntensity).ToString(), PreferenceScope.Global);
    }

    public async Task SetWarmFilterFadeMsAsync(int fadeMs)
    {
        WarmFilterFadeMs = Math.Clamp(fadeMs, 0, 1000);
        await _preferences.SetAsync(PreferenceKeys.WarmFilterFadeMs, WarmFilterFadeMs.ToString(), PreferenceScope.Global);
    }

    private void ApplyWarmFilterVisual(bool animate)
    {
        if (_warmFilterOverlay is null)
        {
            return;
        }

        double target = TargetWarmOpacity;
        _warmStoryboard?.Stop();

        if (!animate || WarmFilterFadeMs <= 0 || !_uiSettings.AnimationsEnabled)
        {
            _warmFilterOverlay.Opacity = target;
            return;
        }

        var sb = new Storyboard();
        var anim = new DoubleAnimation
        {
            To = target,
            Duration = new Duration(TimeSpan.FromMilliseconds(WarmFilterFadeMs)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
        };
        Storyboard.SetTarget(anim, _warmFilterOverlay);
        Storyboard.SetTargetProperty(anim, "Opacity");
        sb.Children.Add(anim);
        _warmStoryboard = sb;
        sb.Begin();
    }

    public async Task SetThemeAsync(ElementTheme theme, bool animate = true)
    {
        if (CurrentTheme == theme)
        {
            return;
        }

        CurrentTheme = theme;
        string serialized = theme switch
        {
            ElementTheme.Light => "Light",
            ElementTheme.Dark => "Dark",
            _ => "System"
        };

        await _preferences.SetAsync(PreferenceKeys.Theme, serialized, PreferenceScope.DeviceLocal);

        if (_rootElement is null)
        {
            return;
        }

        if (!animate || _fadeOverlay is null || !_uiSettings.AnimationsEnabled)
        {
            _rootElement.RequestedTheme = theme;
            return;
        }

        // Duración total ~250 ms (125 ms + 125 ms) alineada al cross-fade de tema de Windows 11.
        const int halfDurationMs = 125;

        var fadeIn = new Storyboard();
        var inAnim = new DoubleAnimation
        {
            From = 0,
            To = 0.45,
            Duration = new Duration(TimeSpan.FromMilliseconds(halfDurationMs)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        Storyboard.SetTarget(inAnim, _fadeOverlay);
        Storyboard.SetTargetProperty(inAnim, "Opacity");
        fadeIn.Children.Add(inAnim);

        fadeIn.Completed += (_, _) =>
        {
            _rootElement.RequestedTheme = theme;

            var fadeOut = new Storyboard();
            var outAnim = new DoubleAnimation
            {
                From = 0.45,
                To = 0,
                Duration = new Duration(TimeSpan.FromMilliseconds(halfDurationMs)),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };
            Storyboard.SetTarget(outAnim, _fadeOverlay);
            Storyboard.SetTargetProperty(outAnim, "Opacity");
            fadeOut.Children.Add(outAnim);
            fadeOut.Begin();
        };

        fadeIn.Begin();
    }
}
