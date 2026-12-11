namespace AetherWall.Core;

/// <summary>
/// The user's wallpaper list and collections. Files are referenced where they are, never copied or modified.
/// Backed by SQLite (<see cref="SqliteLibraryStore"/>) in production, or <see cref="JsonStore{LibraryData}"/> for legacy/tests.
/// </summary>
public sealed class Library
{
    private readonly JsonStore<LibraryData>? _jsonStore;
    private readonly SqliteLibraryStore? _sqliteStore;
    private readonly List<LibraryItem> _items = [];
    private readonly List<WallpaperGroup> _collections = [];
    private readonly Dictionary<string, HashSet<string>> _memberships = new(StringComparer.Ordinal);

    public Library(JsonStore<LibraryData> store)
    {
        _jsonStore = store;
        Reload();
    }

    public Library(SqliteLibraryStore store)
    {
        _sqliteStore = store;
        Reload();
    }

    public static Library OpenDefault() => new(new SqliteLibraryStore(AppPaths.LibraryDbFile, AppPaths.LibraryFile));

    public IReadOnlyList<LibraryItem> Items => _items;

    public IReadOnlyList<WallpaperGroup> Collections => _collections;

    public void Reload()
    {
        _items.Clear();
        _collections.Clear();
        _memberships.Clear();

        if (_sqliteStore is not null)
        {
            _items.AddRange(_sqliteStore.LoadItems());
            _collections.AddRange(_sqliteStore.LoadCollections());
            foreach (var (cid, set) in _sqliteStore.LoadMemberships())
            {
                _memberships[cid] = set;
            }
        }
        else if (_jsonStore is not null)
        {
            _items.AddRange(_jsonStore.Load().Items);
        }
    }

    /// <summary>Adds a file. Returns the existing item if the same path is already there, null if the type is unsupported.</summary>
    public LibraryItem? Add(string path, out bool added)
    {
        added = false;
        var full = Path.GetFullPath(path);
        if (!MediaFormats.TryGetKind(full, out var kind))
        {
            return null;
        }

        var existing = _items.FirstOrDefault(i => string.Equals(i.Path, full, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            return existing;
        }

        var item = new LibraryItem(Guid.NewGuid().ToString("N"), full, kind, DateTimeOffset.UtcNow);
        _items.Add(item);
        if (_sqliteStore is not null)
        {
            _sqliteStore.InsertItem(item);
        }
        else
        {
            SaveJson();
        }

        added = true;
        return item;
    }

    /// <summary>Marks or unmarks an item as favourite. Returns the updated item, or null if the id is unknown.</summary>
    public LibraryItem? SetFavorite(string id, bool favorite)
    {
        var index = _items.FindIndex(i => i.Id == id);
        if (index < 0)
        {
            return null;
        }

        if (_items[index].Favorite != favorite)
        {
            _items[index] = _items[index] with { Favorite = favorite };
            if (_sqliteStore is not null)
            {
                _sqliteStore.UpdateFavorite(id, favorite);
            }
            else
            {
                SaveJson();
            }
        }

        return _items[index];
    }

    public bool Remove(string id)
    {
        var removed = _items.RemoveAll(i => i.Id == id) > 0;
        if (!removed)
        {
            return false;
        }

        foreach (var set in _memberships.Values)
        {
            set.Remove(id);
        }

        if (_sqliteStore is not null)
        {
            _sqliteStore.DeleteItem(id);
        }
        else
        {
            SaveJson();
        }

        return true;
    }

    public WallpaperGroup? CreateCollection(string name)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0)
        {
            return null;
        }

        var existing = _collections.FirstOrDefault(c => string.Equals(c.Name, trimmed, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            return existing;
        }

        var collection = new WallpaperGroup(Guid.NewGuid().ToString("N"), trimmed, DateTimeOffset.UtcNow);
        _collections.Add(collection);
        _collections.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        _sqliteStore?.InsertCollection(collection);
        return collection;
    }

    public bool DeleteCollection(string collectionId)
    {
        var removed = _collections.RemoveAll(c => c.Id == collectionId) > 0;
        if (!removed)
        {
            return false;
        }

        _memberships.Remove(collectionId);
        _sqliteStore?.DeleteCollection(collectionId);
        return true;
    }

    public bool AddToCollection(string collectionId, string itemId)
    {
        if (!_collections.Any(c => c.Id == collectionId) || !_items.Any(i => i.Id == itemId))
        {
            return false;
        }

        if (!_memberships.TryGetValue(collectionId, out var set))
        {
            set = new HashSet<string>(StringComparer.Ordinal);
            _memberships[collectionId] = set;
        }

        if (!set.Add(itemId))
        {
            return false;
        }

        _sqliteStore?.AddMembership(collectionId, itemId);
        return true;
    }

    public bool RemoveFromCollection(string collectionId, string itemId)
    {
        if (!_memberships.TryGetValue(collectionId, out var set) || !set.Remove(itemId))
        {
            return false;
        }

        _sqliteStore?.RemoveMembership(collectionId, itemId);
        return true;
    }

    public bool IsInCollection(string collectionId, string itemId) =>
        _memberships.TryGetValue(collectionId, out var set) && set.Contains(itemId);

    public IReadOnlyList<WallpaperGroup> GetCollectionsForItem(string itemId) =>
        _collections.Where(c => IsInCollection(c.Id, itemId)).ToList();

    private void SaveJson()
    {
        if (_jsonStore is not null)
        {
            _jsonStore.Save(new LibraryData { Items = [.. _items] });
        }
    }
}
