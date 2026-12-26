using MangaReader.Core.Abstractions;
using MangaReader.Core.Enums;
using MangaReader.Core.Models;

namespace MangaReader.App.Services;

/// <summary>
/// Monitorea el tiempo real de lectura activa dentro del lector:
/// - Pausa automáticamente tras 2 minutos sin interacción real del usuario.
/// - Reanuda automáticamente en cuanto el usuario vuelve a interactuar.
/// - No contabiliza el tiempo pausado.
/// - Persiste cada 15 segundos para recuperarse ante cierres inesperados.
/// </summary>
public sealed class ReadingActivityMonitor : IDisposable
{
    public static readonly TimeSpan InactivityThreshold = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(15);

    private readonly IReadingStatsRepository _statsRepository;
    private readonly object _lock = new();

    private Guid? _activeVolumeId;
    private ReadingSession? _currentSession;
    private DateTimeOffset _lastInteractionUtc;
    private DateTimeOffset _lastTickUtc;
    private DateTimeOffset _lastHeartbeatPersistUtc;
    private bool _isPaused;
    private bool _hasWindowFocus = true;
    private Timer? _timer;

    public bool IsPaused
    {
        get { lock (_lock) return _isPaused; }
    }

    public long CurrentSessionActiveSeconds
    {
        get { lock (_lock) return _currentSession?.ActiveSeconds ?? 0; }
    }

    public ReadingActivityMonitor(IReadingStatsRepository statsRepository)
    {
        _statsRepository = statsRepository;
    }

    public async Task StartAsync(Guid volumeId)
    {
        await StopAsync(ReadingSessionEndReason.SwitchedVolume);

        var now = DateTimeOffset.UtcNow;
        var session = new ReadingSession
        {
            Id = Guid.NewGuid(),
            VolumeId = volumeId,
            StartedAtUtc = now,
            LastHeartbeatUtc = now,
            ActiveSeconds = 0,
            EndReason = ReadingSessionEndReason.Active
        };

        await _statsRepository.StartSessionAsync(session);

        lock (_lock)
        {
            _activeVolumeId = volumeId;
            _currentSession = session;
            _lastInteractionUtc = now;
            _lastTickUtc = now;
            _lastHeartbeatPersistUtc = now;
            _isPaused = false;
            _hasWindowFocus = true;
            _timer?.Dispose();
            _timer = new Timer(OnTick, null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        }
    }

    /// <summary>
    /// Debe llamarse únicamente ante interacción real dentro del lector
    /// (cambio de página, tecla, clic o rueda del mouse).
    /// </summary>
    public void RecordUserInteraction()
    {
        var now = DateTimeOffset.UtcNow;
        lock (_lock)
        {
            if (_currentSession is null) return;
            _lastInteractionUtc = now;
            if (_isPaused && _hasWindowFocus)
            {
                _isPaused = false;
                _lastTickUtc = now;
            }
        }
    }

    public void SetWindowFocus(bool hasFocus)
    {
        var now = DateTimeOffset.UtcNow;
        lock (_lock)
        {
            _hasWindowFocus = hasFocus;
            if (!hasFocus)
            {
                _isPaused = true;
            }
            else if (_currentSession is not null && (now - _lastInteractionUtc) < InactivityThreshold)
            {
                _isPaused = false;
                _lastTickUtc = now;
            }
        }
    }

    public async Task StopAsync(ReadingSessionEndReason reason = ReadingSessionEndReason.Closed)
    {
        ReadingSession? sessionToClose;
        lock (_lock)
        {
            _timer?.Dispose();
            _timer = null;
            sessionToClose = _currentSession;
            _currentSession = null;
            _activeVolumeId = null;
            _isPaused = false;
        }

        if (sessionToClose is not null)
        {
            await _statsRepository.EndSessionAsync(
                sessionToClose.Id,
                sessionToClose.ActiveSeconds,
                DateTimeOffset.UtcNow,
                reason);
        }
    }

    private void OnTick(object? state)
    {
        Guid? sessionIdToPersist = null;
        long secondsToPersist = 0;
        DateTimeOffset now = DateTimeOffset.UtcNow;

        lock (_lock)
        {
            if (_currentSession is null)
            {
                return;
            }

            if (!_hasWindowFocus || (now - _lastInteractionUtc) >= InactivityThreshold)
            {
                _isPaused = true;
                _lastTickUtc = now;
                return;
            }

            if (!_isPaused)
            {
                long elapsed = (long)Math.Max(0, (now - _lastTickUtc).TotalSeconds);
                if (elapsed > 0)
                {
                    _currentSession.ActiveSeconds += Math.Min(elapsed, 5);
                }
            }

            _lastTickUtc = now;

            if ((now - _lastHeartbeatPersistUtc) >= HeartbeatInterval)
            {
                _lastHeartbeatPersistUtc = now;
                sessionIdToPersist = _currentSession.Id;
                secondsToPersist = _currentSession.ActiveSeconds;
            }
        }

        if (sessionIdToPersist.HasValue)
        {
            _ = _statsRepository.UpdateSessionHeartbeatAsync(sessionIdToPersist.Value, secondsToPersist, now);
        }
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _timer = null;
    }
}
