namespace Jellyfin.Plugin.UsageQuota.Server;

/// <summary>One row on the "Recent video requests" list.</summary>
public class ActivityEntry
{
    private long _bytes;

    public DateTime Time { get; set; }

    public Guid? UserId { get; set; }

    public Guid? ItemId { get; set; }

    public string Request { get; set; } = string.Empty;

    public string Libraries { get; set; } = string.Empty;

    public string Result { get; set; } = string.Empty;

    public int Requests { get; set; }

    public long Bytes => Interlocked.Read(ref _bytes);

    public void AddBytes(long bytes) => Interlocked.Add(ref _bytes, bytes);
}

/// <summary>
/// Remembers what happened to the last few video and audio requests, to help work out why
/// something was or was not counted. Kept in memory only and cleared by a restart.
/// </summary>
public class ActivityLog
{
    private const int Size = 30;
    private readonly object _lock = new();
    private readonly List<ActivityEntry> _entries = [];

    /// <summary>A video is many small requests, so matching ones share a row.</summary>
    public ActivityEntry Record(Guid? userId, Guid? itemId, string request, string libraries, string result)
    {
        lock (_lock)
        {
            var entry = _entries.Find(e => e.UserId == userId && e.ItemId == itemId
                && e.Request == request && e.Libraries == libraries && e.Result == result);
            if (entry is null)
            {
                entry = new ActivityEntry
                {
                    UserId = userId, ItemId = itemId, Request = request, Libraries = libraries, Result = result
                };
            }
            else
            {
                _entries.Remove(entry);
            }

            entry.Time = DateTime.UtcNow;
            entry.Requests++;
            _entries.Insert(0, entry);
            if (_entries.Count > Size)
            {
                _entries.RemoveAt(Size);
            }

            return entry;
        }
    }

    /// <summary>Newest first.</summary>
    public IReadOnlyList<ActivityEntry> Recent()
    {
        lock (_lock)
        {
            return _entries.ToList();
        }
    }
}
