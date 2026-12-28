using System.Text.Json;

namespace Jellyfin.Plugin.UsageQuota.Core;

/// <summary>
/// Today's byte counts, kept in memory and saved to a small JSON file.
/// "Today" is the server's local date, so everything resets at server midnight.
/// </summary>
public class UsageStore
{
    private readonly object _lock = new();
    private readonly string _file;
    private readonly TimeProvider _time;
    private State _state = new();
    private bool _dirty;

    public UsageStore(string file, TimeProvider time)
    {
        _file = file;
        _time = time;
        Load();
    }

    public void Add(Guid userId, string library, long bytes)
    {
        lock (_lock)
        {
            RollOver();
            var key = Key(userId, library);
            _state.Bytes[key] = _state.Bytes.GetValueOrDefault(key) + bytes;
            _dirty = true;
        }
    }

    public long Get(Guid userId, string library)
    {
        lock (_lock)
        {
            RollOver();
            return _state.Bytes.GetValueOrDefault(Key(userId, library));
        }
    }

    /// <summary>Sets a user's usage for today back to zero.</summary>
    public void Reset(Guid userId, string library)
    {
        lock (_lock)
        {
            RollOver();
            _state.Bytes.Remove(Key(userId, library));
            _dirty = true;
        }
    }

    /// <summary>An admin lifting the limit until midnight.</summary>
    public void SetLifted(Guid userId, string library, bool lifted)
    {
        lock (_lock)
        {
            RollOver();
            if (lifted)
            {
                _state.Lifted.Add(Key(userId, library));
            }
            else
            {
                _state.Lifted.Remove(Key(userId, library));
            }

            _dirty = true;
        }
    }

    public bool IsLifted(Guid userId, string library)
    {
        lock (_lock)
        {
            RollOver();
            return _state.Lifted.Contains(Key(userId, library));
        }
    }

    /// <summary>Writes to disk if anything changed. Safe to call often.</summary>
    public void Save()
    {
        lock (_lock)
        {
            if (!_dirty)
            {
                return;
            }

            // Write a temporary file first so a crash cannot leave a half-written one.
            var temp = _file + ".tmp";
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_file))!);
            File.WriteAllText(temp, JsonSerializer.Serialize(_state));
            File.Move(temp, _file, true);
            _dirty = false;
        }
    }

    // Library names are matched without regard to upper or lower case.
    private static string Key(Guid userId, string library) => $"{userId:N}|{library.ToUpperInvariant()}";

    // Start a fresh day when the date changes.
    private void RollOver()
    {
        var today = _time.GetLocalNow().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        if (_state.Day != today)
        {
            _state = new State { Day = today };
            _dirty = true;
        }
    }

    private void Load()
    {
        try
        {
            if (File.Exists(_file))
            {
                _state = JsonSerializer.Deserialize<State>(File.ReadAllText(_file)) ?? new State();
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            // A damaged file only loses today's counts. It must not stop the server.
            _state = new State();
        }
    }

    private sealed class State
    {
        public string Day { get; set; } = string.Empty;

        public Dictionary<string, long> Bytes { get; set; } = [];

        public HashSet<string> Lifted { get; set; } = [];
    }
}
