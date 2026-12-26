using MangaReader.Data.Database;

namespace MangaReader.Data.Database;

/// <summary>
/// Mantiene la fábrica de conexión SQLite del perfil activo (Invitado o cuenta autenticada).
/// Permite cambiar de base de datos al iniciar/cerrar sesión sin reiniciar la aplicación.
/// </summary>
public sealed class ProfileConnectionAccessor
{
    private readonly object _lock = new();
    private SqliteConnectionFactory _currentFactory;
    private string _currentDatabasePath;

    public ProfileConnectionAccessor(string initialDatabasePath)
    {
        _currentDatabasePath = initialDatabasePath;
        _currentFactory = new SqliteConnectionFactory(initialDatabasePath);
    }

    public string CurrentDatabasePath
    {
        get
        {
            lock (_lock) return _currentDatabasePath;
        }
    }

    public SqliteConnectionFactory CurrentFactory
    {
        get
        {
            lock (_lock) return _currentFactory;
        }
    }

    public void SwitchDatabase(string newDatabasePath)
    {
        lock (_lock)
        {
            _currentDatabasePath = newDatabasePath;
            _currentFactory = new SqliteConnectionFactory(newDatabasePath);
        }
    }
}
