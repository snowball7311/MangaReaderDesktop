namespace MangaReader.Core.Enums;

public enum DocumentFormat
{
    Unknown = 0,
    Cbz = 1,
    Cbr = 2,
    Pdf = 3
}

public enum ReadingDirection
{
    /// <summary>Derecha a izquierda (manga japonés). Primera página individual a la derecha.</summary>
    RightToLeft = 0,

    /// <summary>Izquierda a derecha (cómic occidental). Primera página individual a la izquierda.</summary>
    LeftToRight = 1
}

public enum PageLayoutMode
{
    DoublePage = 0,
    SinglePage = 1
}

public enum ContinuationMode
{
    AskConfirmation = 0,
    AutoOpenNext = 1
}

public enum ReadingEventType
{
    Opened = 0,
    ValidReadStarted = 1,
    PageChanged = 2,
    Completed = 3
}

public enum PreferenceScope
{
    Global = 0,
    DeviceLocal = 1
}
