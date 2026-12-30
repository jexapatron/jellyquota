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
    private UsageSnapshot _state = new();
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

    /// <summary>Adds to the server-wide total for this calendar year.</summary>
    public void AddToYearTotal(long bytes, Guid userId = default)
    {
        lock (_lock)
        {
            RollOver();
            _state.YearBytes += bytes;

            // An empty ID means no particular person (an API key, or an unknown user).
            if (userId != Guid.Empty)
            {
                var key = userId.ToString("N");
                _state.UserYearBytes[key] = _state.UserYearBytes.GetValueOrDefault(key) + bytes;
            }

            _dirty = true;
        }
    }

    /// <summary>All data counted this year. Starts again on 1 January (server time).</summary>
    public (int Year, long Bytes) YearTotal()
    {
        lock (_lock)
        {
            RollOver();
            return (_state.Year, _state.YearBytes);
        }
    }

    /// <summary>This year's data for each user, by user ID.</summary>
    public Dictionary<string, long> UserYearTotals()
    {
        lock (_lock)
        {
            RollOver();
            return new Dictionary<string, long>(_state.UserYearBytes);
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

    /// <summary>A copy of the current numbers, for a backup.</summary>
    public UsageSnapshot Export()
    {
        lock (_lock)
        {
            RollOver();
            return Copy(_state);
        }
    }

    /// <summary>
    /// Replaces the current numbers with a backup. Old daily numbers are dropped if the backup
    /// is from an earlier day, and the yearly total if it is from an earlier year.
    /// </summary>
    public void Import(UsageSnapshot snapshot)
    {
        lock (_lock)
        {
            _state = Copy(snapshot);
            _dirty = true;
            RollOver();
        }
    }

    private static UsageSnapshot Copy(UsageSnapshot source)
        => JsonSerializer.Deserialize<UsageSnapshot>(JsonSerializer.Serialize(source))!;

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

    // Start a fresh day when the date changes, and a fresh yearly total on 1 January.
    private void RollOver()
    {
        var now = _time.GetLocalNow();
        if (_state.Year != now.Year)
        {
            _state.Year = now.Year;
            _state.YearBytes = 0;
            _state.UserYearBytes = [];
            _dirty = true;
        }

        var today = now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        if (_state.Day != today)
        {
            // Only the daily numbers start over. The yearly total carries across days.
            _state = new UsageSnapshot { Day = today, Year = _state.Year, YearBytes = _state.YearBytes, UserYearBytes = _state.UserYearBytes };
            _dirty = true;
        }
    }

    private void Load()
    {
        try
        {
            if (File.Exists(_file))
            {
                _state = JsonSerializer.Deserialize<UsageSnapshot>(File.ReadAllText(_file)) ?? new UsageSnapshot();
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            // A damaged file only loses today's counts. It must not stop the server.
            _state = new UsageSnapshot();
        }
    }
}

/// <summary>Everything the store remembers. This is both the saved file and the backup format.</summary>
public sealed class UsageSnapshot
{
    public string Day { get; set; } = string.Empty;

    public Dictionary<string, long> Bytes { get; set; } = [];

    public HashSet<string> Lifted { get; set; } = [];

    public int Year { get; set; }

    public long YearBytes { get; set; }

    public Dictionary<string, long> UserYearBytes { get; set; } = [];
}
    public long YearBytes { get; set; }
}
