using System.Text.Json;
using TinyVoice.Core.Abstractions;
using TinyVoice.Core.Models;

namespace TinyVoice.Core.Services;

public sealed class HistoryStore : IHistoryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _lock = new();
    private readonly string _filePath;

    public HistoryStore(string? filePath = null)
    {
        _filePath = filePath ?? AppPaths.HistoryFilePath;
    }

    public IReadOnlyList<DictationHistoryEntry> Load()
    {
        lock (_lock)
        {
            try
            {
                if (!File.Exists(_filePath))
                {
                    return [];
                }

                var json = File.ReadAllText(_filePath);
                var items = JsonSerializer.Deserialize<List<DictationHistoryEntry>>(json, JsonOptions);
                return items ?? [];
            }
            catch
            {
                return [];
            }
        }
    }

    public void Append(DictationHistoryEntry entry, int maxEntries)
    {
        if (string.IsNullOrWhiteSpace(entry.Text))
        {
            return;
        }

        lock (_lock)
        {
            var list = Load().ToList();
            list.Insert(0, entry);
            var limit = Math.Max(1, maxEntries);
            if (list.Count > limit)
            {
                list.RemoveRange(limit, list.Count - limit);
            }
            PersistUnsafe(list);
        }
    }

    public void Delete(string id)
    {
        lock (_lock)
        {
            var list = Load().Where(x => x.Id != id).ToList();
            PersistUnsafe(list);
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            PersistUnsafe([]);
        }
    }

    private void PersistUnsafe(List<DictationHistoryEntry> list)
    {
        var dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tempPath = _filePath + ".tmp";
        File.WriteAllText(tempPath, JsonSerializer.Serialize(list, JsonOptions));
        File.Move(tempPath, _filePath, overwrite: true);
    }
}
