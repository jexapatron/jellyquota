using System.Collections.Concurrent;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.UsageQuota.Server;

/// <summary>Answers "which library is this item in?" and remembers the answer for a few minutes.</summary>
public class LibraryResolver(ILibraryManager libraryManager)
{
    private readonly ConcurrentDictionary<Guid, (string[] Names, DateTime Expires)> _cache = new();

    public virtual IReadOnlyList<string> LibrariesFor(Guid itemId)
    {
        if (_cache.TryGetValue(itemId, out var hit) && hit.Expires > DateTime.UtcNow)
        {
            return hit.Names;
        }

        var names = Find(itemId);

        // An empty answer is only remembered briefly, so a new or rescanned item is picked up.
        var keep = names.Length > 0 ? TimeSpan.FromMinutes(5) : TimeSpan.FromSeconds(10);
        _cache[itemId] = (names, DateTime.UtcNow + keep);
        return names;
    }

    private string[] Find(Guid itemId)
    {
        var item = libraryManager.GetItemById(itemId);
        if (item is null)
        {
            return [];
        }

        // First match the file's path against each library's folders. These are the same
        // library names the settings page lists.
        if (!string.IsNullOrEmpty(item.Path))
        {
            var byPath = libraryManager.GetVirtualFolders()
                .Where(folder => folder.Locations.Any(location => IsInside(item.Path, location)))
                .Select(folder => folder.Name)
                .ToArray();
            if (byPath.Length > 0)
            {
                return byPath;
            }
        }

        // Otherwise ask Jellyfin which collection folder the item hangs under.
        return libraryManager.GetCollectionFolders(item).Select(f => f.Name).ToArray();
    }

    // "/media/tv" contains "/media/tv/show.mkv" but not "/media/tv-old/show.mkv".
    private static bool IsInside(string path, string folder)
    {
        var root = folder.TrimEnd('/', '\\');
        return path.Length > root.Length
               && path.StartsWith(root, StringComparison.OrdinalIgnoreCase)
               && path[root.Length] is '/' or '\\';
    }
}
