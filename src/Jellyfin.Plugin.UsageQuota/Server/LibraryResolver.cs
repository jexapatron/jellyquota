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

        var item = libraryManager.GetItemById(itemId);
        string[] names = item is null
            ? []
            : libraryManager.GetCollectionFolders(item).Select(f => f.Name).ToArray();

        _cache[itemId] = (names, DateTime.UtcNow.AddMinutes(5));
        return names;
    }
}
