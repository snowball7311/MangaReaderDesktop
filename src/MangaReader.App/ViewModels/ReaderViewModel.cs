using CommunityToolkit.Mvvm.ComponentModel;
using MangaReader.App.Services;
using MangaReader.Core.Abstractions;
using MangaReader.Core.Enums;
using MangaReader.Core.Layout;
using MangaReader.Core.Models;
using MangaReader.Core.Tracking;
using MangaReader.Documents.Caching;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace MangaReader.App.ViewModels;

public sealed partial class ReaderViewModel : ObservableObject, IAsyncDisposable
{
    private readonly ILibraryRepository _libraryRepository;
    private readonly IProgressRepository _progressRepository;
    private readonly IPreferencesRepository _preferences;
    private readonly IDocumentReaderFactory _readerFactory;
    private readonly ThemeService _themeService;
    private readonly PageMemoryCache _pageCache = new(160 * 1024 * 1024);

    private IDocumentReader? _reader;
    private IReadOnlyList<PageSize> _pageSizes = [];
    private IReadOnlyList<PageSpread> _spreads = [];
    private Volume? _currentVolume;
    private ReadingProgress? _currentProgress;
    private CancellationTokenSource? _saveDebounceCts;
    private CancellationTokenSource? _renderCts;
    private readonly List<ReadingEvent> _pendingEvents = [];
    private readonly object _pendingLock = new();
    private bool _hasPendingSave;
    private bool _syncingWarmFilter;

    [ObservableProperty]
    public partial string HeaderTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string PageIndicatorText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LeftPageNumberText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RightPageNumberText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SinglePageNumberText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DirectionButtonText { get; set; } = "RTL";

    [ObservableProperty]
    public partial string LayoutButtonText { get; set; } = "Doble";

    [ObservableProperty]
    public partial BitmapImage? LeftPageImage { get; set; }

    [ObservableProperty]
    public partial BitmapImage? RightPageImage { get; set; }

    [ObservableProperty]
    public partial BitmapImage? SingleCenterImage { get; set; }

    [ObservableProperty]
    public partial BitmapImage? LoadingCoverImage { get; set; }

    [ObservableProperty]
    public partial bool IsSingleCenterVisible { get; set; }

    [ObservableProperty]
    public partial bool IsDoubleGridVisible { get; set; } = true;

    [ObservableProperty]
    public partial bool IsLeftNumberVisible { get; set; }

    [ObservableProperty]
    public partial bool IsRightNumberVisible { get; set; }

    [ObservableProperty]
    public partial bool IsSpineVisible { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial bool IsRightToLeft { get; set; } = true;

    [ObservableProperty]
    public partial bool IsDoublePage { get; set; } = true;

    [ObservableProperty]
    public partial bool IsFitToWindow { get; set; } = true;

    [ObservableProperty]
    public partial bool EnablePageTurnAnimation { get; set; } = true;

    [ObservableProperty]
    public partial bool AutoOpenNextVolume { get; set; }

    [ObservableProperty]
    public partial bool WarmFilterEnabled { get; set; }

    [ObservableProperty]
    public partial double WarmFilterIntensity { get; set; } = 30;

    [ObservableProperty]
    public partial int CurrentSpreadIndex { get; set; }

    public bool CanGoBack => CurrentSpreadIndex > 0;
    public bool CanGoForward => CurrentSpreadIndex < _spreads.Count - 1;
    public Guid? CurrentVolumeId => _currentVolume?.Id;
    public Volume? CurrentVolume => _currentVolume;
    public string CurrentSeriesTitle => HeaderTitle;
    public int CurrentPageIndex =>
        CurrentSpreadIndex >= 0 && CurrentSpreadIndex < _spreads.Count
            ? _spreads[CurrentSpreadIndex].PrimaryPageIndex
            : 0;
    public string? ErrorMessage { get; private set; }

    public void SetError(string message) => ErrorMessage = message;

    public ReaderViewModel(
        ILibraryRepository libraryRepository,
        IProgressRepository progressRepository,
        IPreferencesRepository preferences,
        IDocumentReaderFactory readerFactory,
        ThemeService themeService)
    {
        _libraryRepository = libraryRepository;
        _progressRepository = progressRepository;
        _preferences = preferences;
        _readerFactory = readerFactory;
        _themeService = themeService;
    }

    partial void OnWarmFilterEnabledChanged(bool value)
    {
        if (_syncingWarmFilter) return;
        _ = _themeService.SetWarmFilterAsync(value, WarmFilterIntensity);
    }

    partial void OnWarmFilterIntensityChanged(double value)
    {
        if (_syncingWarmFilter) return;
        _ = _themeService.SetWarmFilterAsync(WarmFilterEnabled, value);
    }

    public async Task<bool> OpenVolumeAsync(Guid volumeId)
    {
        IsLoading = true;
        ErrorMessage = null;
        try
        {
            CancelPendingRender();
            await FlushPendingProgressAsync();
            await ReleaseReaderAsync();

            var volume = await _libraryRepository.GetVolumeByIdAsync(volumeId);
            if (volume is null)
            {
                ErrorMessage = "No se encontró el tomo en la biblioteca.";
                return false;
            }

            if (string.IsNullOrWhiteSpace(volume.FilePath) || !File.Exists(volume.FilePath))
            {
                await _libraryRepository.MarkVolumeMissingAsync(volume.Id, true);
                ErrorMessage = string.IsNullOrWhiteSpace(volume.FilePath)
                    ? "Este tomo está sincronizado desde otro dispositivo, pero el archivo no se encuentra en esta computadora. Importalo o reubicalo desde Biblioteca para leerlo acá."
                    : "El archivo original no está disponible en su ruta. Si lo moviste o lo sincronizaste desde otro dispositivo, podés reubicarlo desde Biblioteca.";
                return false;
            }

            // Solo cargar la portada desde disco si no fue precargada por ReaderLaunchArgs.
            if (LoadingCoverImage is null && !string.IsNullOrWhiteSpace(volume.CoverPath) && File.Exists(volume.CoverPath))
            {
                LoadingCoverImage = await LoadCoverBitmapFromFileAsync(volume.CoverPath);
            }
            HeaderTitle = volume.Title;

            await LoadPreferencesAsync();

            _currentVolume = volume;
            _currentProgress = await _progressRepository.GetProgressAsync(volume.Id);
            _reader = await _readerFactory.OpenAsync(volume.FilePath);

            var sizes = new PageSize[_reader.PageCount];
            for (int i = 0; i < _reader.PageCount; i++)
            {
                sizes[i] = await _reader.GetPageSizeAsync(i);
            }

            _pageSizes = sizes;
            HeaderTitle = volume.Title;

            var openResult = ReadingSessionTracker.RecordOpened(
                volume.Id,
                _reader.PageCount,
                _currentProgress,
                Environment.MachineName,
                DateTimeOffset.UtcNow);
            _currentProgress = openResult.Progress;
            await _progressRepository.SaveProgressAndEventsAsync(openResult.Progress, openResult.Events);

            RebuildSpreads();

            int resumePage = _currentProgress?.LastPageIndex ?? 0;
            CurrentSpreadIndex = SpreadCalculator.FindSpreadIndexForPage(_spreads, resumePage);
            IsFitToWindow = true;

            await RenderCurrentSpreadAsync(trackProgress: false);
            return true;
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            return false;
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task<(bool Moved, Volume? NextVolumeToOffer)> GoNextAsync()
    {
        if (_spreads.Count == 0) return (false, null);

        if (CurrentSpreadIndex < _spreads.Count - 1)
        {
            CurrentSpreadIndex++;
            await RenderCurrentSpreadAsync(trackProgress: true);
            return (true, null);
        }

        if (_currentVolume is not null)
        {
            var next = await _libraryRepository.GetNextVolumeInSeriesAsync(_currentVolume.Id);
            return (false, next);
        }

        return (false, null);
    }

    public async Task<bool> GoPreviousAsync()
    {
        if (CurrentSpreadIndex <= 0) return false;

        CurrentSpreadIndex--;
        await RenderCurrentSpreadAsync(trackProgress: true);
        return true;
    }

    public async Task ToggleDirectionAsync()
    {
        int anchorPage = GetCurrentPrimaryPageIndex();
        IsRightToLeft = !IsRightToLeft;
        DirectionButtonText = IsRightToLeft ? "RTL" : "LTR";
        RebuildSpreads();
        CurrentSpreadIndex = SpreadCalculator.FindSpreadIndexForPage(_spreads, anchorPage);
        await RenderCurrentSpreadAsync(trackProgress: false);
    }

    public async Task ToggleLayoutModeAsync()
    {
        int anchorPage = GetCurrentPrimaryPageIndex();
        IsDoublePage = !IsDoublePage;
        LayoutButtonText = IsDoublePage ? "Doble" : "Individual";
        RebuildSpreads();
        CurrentSpreadIndex = SpreadCalculator.FindSpreadIndexForPage(_spreads, anchorPage);
        await RenderCurrentSpreadAsync(trackProgress: false);
    }

    public async Task FlushPendingProgressAsync()
    {
        CancellationTokenSource? oldCts = Interlocked.Exchange(ref _saveDebounceCts, null);
        if (oldCts is not null)
        {
            oldCts.Cancel();
            oldCts.Dispose();
        }

        ReadingProgress? snapshot;
        List<ReadingEvent> eventsSnapshot;
        lock (_pendingLock)
        {
            if (!_hasPendingSave || _currentProgress is null)
            {
                return;
            }

            _hasPendingSave = false;
            snapshot = _currentProgress;
            eventsSnapshot = _pendingEvents.ToList();
            _pendingEvents.Clear();
        }

        await _progressRepository.SaveProgressAndEventsAsync(snapshot, eventsSnapshot);
    }

    private async Task LoadPreferencesAsync()
    {
        IsRightToLeft = !string.Equals(await _preferences.GetAsync(PreferenceKeys.ReadingDirection), "LTR", StringComparison.OrdinalIgnoreCase);
        IsDoublePage = !string.Equals(await _preferences.GetAsync(PreferenceKeys.LayoutMode), "Single", StringComparison.OrdinalIgnoreCase);
        EnablePageTurnAnimation = !string.Equals(await _preferences.GetAsync(PreferenceKeys.PageTurnAnimation), "false", StringComparison.OrdinalIgnoreCase);
        AutoOpenNextVolume = string.Equals(await _preferences.GetAsync(PreferenceKeys.ContinuationMode), "Auto", StringComparison.OrdinalIgnoreCase);

        _syncingWarmFilter = true;
        try
        {
            WarmFilterEnabled = _themeService.WarmFilterEnabled;
            WarmFilterIntensity = _themeService.WarmFilterIntensity;
        }
        finally
        {
            _syncingWarmFilter = false;
        }

        DirectionButtonText = IsRightToLeft ? "RTL" : "LTR";
        LayoutButtonText = IsDoublePage ? "Doble" : "Individual";
    }

    private void RebuildSpreads()
    {
        var direction = IsRightToLeft ? ReadingDirection.RightToLeft : ReadingDirection.LeftToRight;
        var mode = IsDoublePage ? PageLayoutMode.DoublePage : PageLayoutMode.SinglePage;
        _spreads = SpreadCalculator.BuildSpreads(_pageSizes, direction, mode);
    }

    private int GetCurrentPrimaryPageIndex()
    {
        if (_spreads.Count == 0) return 0;
        int idx = Math.Clamp(CurrentSpreadIndex, 0, _spreads.Count - 1);
        return _spreads[idx].PrimaryPageIndex;
    }

    private void CancelPendingRender()
    {
        var old = Interlocked.Exchange(ref _renderCts, null);
        if (old is not null)
        {
            old.Cancel();
            old.Dispose();
        }
    }

    private (int MaxWidth, int MaxHeight) GetOptimalRenderBounds(bool isWide)
    {
        if (_reader is not null && _reader.Format != DocumentFormat.Pdf)
        {
            return (0, 0);
        }

        return isWide ? (2400, 1800) : (1200, 1800);
    }

    private async Task RenderCurrentSpreadAsync(bool trackProgress)
    {
        if (_reader is null || _currentVolume is null || _spreads.Count == 0)
        {
            return;
        }

        CancelPendingRender();
        var cts = new CancellationTokenSource();
        _renderCts = cts;
        var ct = cts.Token;

        var spreadIndex = Math.Clamp(CurrentSpreadIndex, 0, _spreads.Count - 1);
        var spread = _spreads[spreadIndex];
        int totalPages = _reader.PageCount;

        int maxVisiblePage = spread.MaxPageIndex;
        int pct = (int)Math.Round(ReadingSessionTracker.CalculatePercent(maxVisiblePage, totalPages), MidpointRounding.AwayFromZero);
        PageIndicatorText = spread.LeftPageIndex.HasValue && spread.RightPageIndex.HasValue
            ? $"Páginas {Math.Min(spread.LeftPageIndex.Value, spread.RightPageIndex.Value) + 1}-{maxVisiblePage + 1} / {totalPages}  ({pct} %)"
            : $"Página {spread.PrimaryPageIndex + 1} / {totalPages}  ({pct} %)";

        if (trackProgress)
        {
            var result = ReadingSessionTracker.RecordPageViewed(
                _currentVolume.Id,
                maxVisiblePage,
                totalPages,
                _currentProgress,
                Environment.MachineName,
                DateTimeOffset.UtcNow);

            _currentProgress = result.Progress;

            lock (_pendingLock)
            {
                _pendingEvents.AddRange(result.Events);
                _hasPendingSave = true;
            }

            if (result.BecameActiveNow || result.ReachedEndNow)
            {
                _ = FlushPendingProgressAsync();
            }
            else
            {
                ScheduleDebouncedSave();
            }
        }

        try
        {
            var (maxW, maxH) = GetOptimalRenderBounds(spread.IsWideSpread);
            bool showCentered = spread.IsWideSpread || !IsDoublePage;

            if (showCentered)
            {
                var img = await LoadBitmapAsync(spread.PrimaryPageIndex, maxW, maxH, ct);
                if (ct.IsCancellationRequested) return;

                SingleCenterImage = img;
                SinglePageNumberText = (spread.PrimaryPageIndex + 1).ToString();
                LeftPageImage = null;
                RightPageImage = null;
                LeftPageNumberText = string.Empty;
                RightPageNumberText = string.Empty;
                IsLeftNumberVisible = false;
                IsRightNumberVisible = false;
                IsSingleCenterVisible = true;
                IsDoubleGridVisible = false;
                IsSpineVisible = false;
            }
            else
            {
                var leftTask = spread.LeftPageIndex.HasValue
                    ? LoadBitmapAsync(spread.LeftPageIndex.Value, maxW, maxH, ct)
                    : Task.FromResult<BitmapImage?>(null);
                var rightTask = spread.RightPageIndex.HasValue
                    ? LoadBitmapAsync(spread.RightPageIndex.Value, maxW, maxH, ct)
                    : Task.FromResult<BitmapImage?>(null);

                await Task.WhenAll(leftTask, rightTask);
                if (ct.IsCancellationRequested) return;

                SingleCenterImage = null;
                SinglePageNumberText = string.Empty;
                IsSingleCenterVisible = false;
                IsDoubleGridVisible = true;
                LeftPageImage = await leftTask;
                RightPageImage = await rightTask;
                LeftPageNumberText = spread.LeftPageIndex.HasValue ? (spread.LeftPageIndex.Value + 1).ToString() : string.Empty;
                RightPageNumberText = spread.RightPageIndex.HasValue ? (spread.RightPageIndex.Value + 1).ToString() : string.Empty;
                IsLeftNumberVisible = spread.LeftPageIndex.HasValue;
                IsRightNumberVisible = spread.RightPageIndex.HasValue;
                IsSpineVisible = spread.LeftPageIndex.HasValue && spread.RightPageIndex.HasValue;
            }

            PreloadAdjacentPages(spreadIndex);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void ScheduleDebouncedSave()
    {
        var oldCts = Interlocked.Exchange(ref _saveDebounceCts, new CancellationTokenSource());
        if (oldCts is not null)
        {
            oldCts.Cancel();
            oldCts.Dispose();
        }

        var token = _saveDebounceCts!.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(400, token);
                await FlushPendingProgressAsync();
            }
            catch (OperationCanceledException)
            {
            }
        }, token);
    }

    private void PreloadAdjacentPages(int centerSpreadIndex)
    {
        if (_reader is null || _currentVolume is null) return;

        var reader = _reader;
        var volumeId = _currentVolume.Id;
        var indicesToPreload = new List<(int PageIndex, bool IsWide)>();

        int[] offsets = [1, -1, 2];
        foreach (int offset in offsets)
        {
            int idx = centerSpreadIndex + offset;
            if (idx >= 0 && idx < _spreads.Count)
            {
                var sp = _spreads[idx];
                foreach (var pageIdx in sp.GetPageIndices())
                {
                    indicesToPreload.Add((pageIdx, sp.IsWideSpread));
                }
            }
        }

        _ = Task.Run(async () =>
        {
            foreach (var (pageIdx, isWide) in indicesToPreload)
            {
                string key = $"{volumeId}:{pageIdx}";
                if (!_pageCache.TryGet(key, out _))
                {
                    try
                    {
                        var (maxW, maxH) = GetOptimalRenderBounds(isWide);
                        var bytes = await reader.RenderPageAsync(pageIdx, maxW, maxH);
                        _pageCache.Set(key, bytes);
                    }
                    catch
                    {
                    }
                }
            }
        });
    }

    private async Task<BitmapImage?> LoadBitmapAsync(int pageIndex, int maxWidth, int maxHeight, CancellationToken ct)
    {
        string key = $"{_currentVolume!.Id}:{pageIndex}";
        if (!_pageCache.TryGet(key, out byte[] bytes))
        {
            bytes = await _reader!.RenderPageAsync(pageIndex, maxWidth, maxHeight, ct);
            _pageCache.Set(key, bytes);
        }

        ct.ThrowIfCancellationRequested();

        var bitmap = new BitmapImage();
        using var stream = new InMemoryRandomAccessStream();
        using var writer = new DataWriter(stream.GetOutputStreamAt(0));
        writer.WriteBytes(bytes);
        await writer.StoreAsync();
        await writer.FlushAsync();
        writer.DetachStream();
        stream.Seek(0);
        await bitmap.SetSourceAsync(stream);
        return bitmap;
    }

    private async Task ReleaseReaderAsync()
    {
        _pageCache.Clear();
        if (_reader is not null)
        {
            await _reader.DisposeAsync();
            _reader = null;
        }
    }

    public static async Task<BitmapImage> LoadCoverBitmapFromFileAsync(string filePath)
    {
        byte[] bytes = await File.ReadAllBytesAsync(filePath);
        var bitmap = new BitmapImage();
        using var stream = new InMemoryRandomAccessStream();
        using var writer = new DataWriter(stream.GetOutputStreamAt(0));
        writer.WriteBytes(bytes);
        await writer.StoreAsync();
        await writer.FlushAsync();
        writer.DetachStream();
        stream.Seek(0);
        await bitmap.SetSourceAsync(stream);
        return bitmap;
    }

    public async ValueTask DisposeAsync()
    {
        CancelPendingRender();
        await FlushPendingProgressAsync();
        await ReleaseReaderAsync();
    }
}
