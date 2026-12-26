namespace MangaReader.Documents.Caching;

/// <summary>
/// Caché LRU simple y segura para hilos para páginas renderizadas en memoria.
/// </summary>
public sealed class PageMemoryCache
{
    private readonly long _maxBytes;
    private readonly object _lock = new();
    private readonly Dictionary<string, LinkedListNode<CacheItem>> _map = new();
    private readonly LinkedList<CacheItem> _lru = new();
    private long _currentBytes;

    public PageMemoryCache(long maxBytes = 64 * 1024 * 1024)
    {
        _maxBytes = Math.Max(1024 * 1024, maxBytes);
    }

    public bool TryGet(string key, out byte[] value)
    {
        lock (_lock)
        {
            if (_map.TryGetValue(key, out var node))
            {
                _lru.Remove(node);
                _lru.AddFirst(node);
                value = node.Value.Data;
                return true;
            }
        }

        value = [];
        return false;
    }

    public void Set(string key, byte[] data)
    {
        if (data.LongLength > _maxBytes)
        {
            return;
        }

        lock (_lock)
        {
            if (_map.TryGetValue(key, out var existing))
            {
                _currentBytes -= existing.Value.Data.LongLength;
                _lru.Remove(existing);
                _map.Remove(key);
            }

            while (_currentBytes + data.LongLength > _maxBytes && _lru.Last is not null)
            {
                var tail = _lru.Last;
                _lru.RemoveLast();
                _map.Remove(tail.Value.Key);
                _currentBytes -= tail.Value.Data.LongLength;
            }

            var node = _lru.AddFirst(new CacheItem(key, data));
            _map[key] = node;
            _currentBytes += data.LongLength;
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _map.Clear();
            _lru.Clear();
            _currentBytes = 0;
        }
    }

    private sealed record CacheItem(string Key, byte[] Data);
}
