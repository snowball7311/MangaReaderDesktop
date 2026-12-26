namespace MangaReader.Core.Enums;

public enum AuthProviderType
{
    Guest = 0,
    Microsoft = 1,
    Google = 2
}

public enum ReadingSessionEndReason
{
    Active = 0,
    Closed = 1,
    SwitchedVolume = 2,
    IdleTimeout = 3,
    AppCrashRecovered = 4,
    SignedOut = 5
}
