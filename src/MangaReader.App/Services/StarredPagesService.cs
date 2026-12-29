using System.Text.Json;
using MangaReader.Auth.Sync;
using MangaReader.Core.Models;

namespace MangaReader.App.Services;

public sealed class StarredPagesService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private readonly ProfileContext _profileContext;
    private readonly object _lock = new();

    public StarredPagesService(ProfileContext profileContext)
    {
        _profileContext = profileContext;
    }

    private string StoragePathForProfile(Guid profileId)
    {
        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MangaReader",
            "profiles",
            profileId.ToString("D").ToLowerInvariant());
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, "starred_pages.json");
    }

    public List<SyncStarredPageDto> LoadAll(Guid? profileId = null)
    {
        Guid pid = profileId ?? _profileContext.ActiveProfile.Id;
        string path = StoragePathForProfile(pid);
        lock (_lock)
        {
            if (!File.Exists(path)) return [];
            try
            {
                string json = File.ReadAllText(path);
                return JsonSerializer.Deserialize<List<SyncStarredPageDto>>(json, JsonOptions) ?? [];
            }
            catch
            {
                return [];
            }
        }
    }

    public List<SyncStarredPageDto> LoadActive(Guid? profileId = null) =>
        LoadAll(profileId)
            .Where(s => s.DeletedAtUtc is null)
            .OrderByDescending(s => s.UpdatedAtUtc)
            .ToList();

    public void SaveAll(List<SyncStarredPageDto> items, Guid? profileId = null)
    {
        Guid pid = profileId ?? _profileContext.ActiveProfile.Id;
        string path = StoragePathForProfile(pid);
        lock (_lock)
        {
            string json = JsonSerializer.Serialize(items, JsonOptions);
            File.WriteAllText(path, json);
        }
    }

    public static string BuildKey(string? contentHash, string? fileHash, string volumeId, int pageIndex)
    {
        string volKey = !string.IsNullOrWhiteSpace(contentHash)
            ? $"c:{contentHash.ToLowerInvariant()}"
            : (!string.IsNullOrWhiteSpace(fileHash)
                ? $"f:{fileHash.ToLowerInvariant()}"
                : $"id:{volumeId.ToLowerInvariant()}");
        return $"{volKey}#p{pageIndex}";
    }

    public bool IsStarred(Volume volume, int pageIndex)
    {
        string key = BuildKey(volume.ContentHash, volume.FileHash, volume.Id.ToString("D"), pageIndex);
        return LoadAll().Any(s =>
            s.DeletedAtUtc is null &&
            BuildKey(s.ContentHash, s.FileHash, s.VolumeId, s.PageIndex) == key);
    }

    public bool Toggle(Volume volume, string seriesTitle, int pageIndex, string deviceId)
    {
        var items = LoadAll();
        string key = BuildKey(volume.ContentHash, volume.FileHash, volume.Id.ToString("D"), pageIndex);
        var now = DateTimeOffset.UtcNow;

        var existing = items.FirstOrDefault(s => BuildKey(s.ContentHash, s.FileHash, s.VolumeId, s.PageIndex) == key);
        bool nowStarred;
        if (existing is not null)
        {
            existing.VolumeId = volume.Id.ToString("D").ToLowerInvariant();
            existing.FileHash = (volume.FileHash ?? string.Empty).ToLowerInvariant();
            existing.ContentHash = string.IsNullOrWhiteSpace(volume.ContentHash) ? null : volume.ContentHash.ToLowerInvariant();
            existing.SeriesTitle = seriesTitle;
            existing.VolumeLabel = string.IsNullOrWhiteSpace(volume.VolumeLabel) ? volume.Title : volume.VolumeLabel;
            existing.PageIndex = pageIndex;
            existing.UpdatedAtUtc = now;
            existing.DeletedAtUtc = existing.DeletedAtUtc is null ? now : null;
            existing.LastModifiedByDeviceId = deviceId;
            existing.SyncVersion += 1;
            nowStarred = existing.DeletedAtUtc is null;
        }
        else
        {
            items.Add(new SyncStarredPageDto
            {
                Id = Guid.NewGuid().ToString("D").ToLowerInvariant(),
                VolumeId = volume.Id.ToString("D").ToLowerInvariant(),
                FileHash = (volume.FileHash ?? string.Empty).ToLowerInvariant(),
                ContentHash = string.IsNullOrWhiteSpace(volume.ContentHash) ? null : volume.ContentHash.ToLowerInvariant(),
                SeriesTitle = seriesTitle,
                VolumeLabel = string.IsNullOrWhiteSpace(volume.VolumeLabel) ? volume.Title : volume.VolumeLabel,
                PageIndex = pageIndex,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
                DeletedAtUtc = null,
                LastModifiedByDeviceId = deviceId,
                SyncVersion = 1
            });
            nowStarred = true;
        }

        SaveAll(items);
        return nowStarred;
    }

    public void UnstarByKey(string key, string deviceId)
    {
        var items = LoadAll();
        var now = DateTimeOffset.UtcNow;
        var existing = items.FirstOrDefault(s => BuildKey(s.ContentHash, s.FileHash, s.VolumeId, s.PageIndex) == key);
        if (existing is null) return;
        existing.DeletedAtUtc = now;
        existing.UpdatedAtUtc = now;
        existing.LastModifiedByDeviceId = deviceId;
        existing.SyncVersion += 1;
        SaveAll(items);
    }
}
