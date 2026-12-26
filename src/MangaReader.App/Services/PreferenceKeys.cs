namespace MangaReader.App.Services;

public static class PreferenceKeys
{
    public const string Theme = "ui.theme";                         // "System" | "Light" | "Dark"
    public const string WarmFilterEnabled = "reader.warm.enabled";  // "true" | "false"
    public const string WarmFilterIntensity = "reader.warm.level";  // "0".."100"
    public const string WarmFilterFadeMs = "reader.warm.fadeMs";    // "0".."1000"
    public const string ReadingDirection = "reader.direction";      // "RTL" | "LTR"
    public const string LayoutMode = "reader.layout";               // "Double" | "Single"
    public const string PageTurnAnimation = "reader.animation";     // "true" | "false"
    public const string ContinuationMode = "reader.continuation";   // "Ask" | "Auto"
    public const string ManagedLibraryPath = "library.managedPath"; // ruta local
}
