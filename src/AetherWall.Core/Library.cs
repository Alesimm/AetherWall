namespace AetherWall.Core;

/// <summary>The user's wallpaper list. Files are referenced where they are, never copied or modified.</summary>
public sealed class Library(JsonStore<LibraryData> store)
{
    private LibraryData _data = store.Load();

    public IReadOnlyList<LibraryItem> Items => _data.Items;

    public void Reload() => _data = store.Load();

    /// <summary>Adds a file. Returns the existing item if the same path is already there, null if the type is unsupported.</summary>
    public LibraryItem? Add(string path, out bool added)
    {
        added = false;
        var full = Path.GetFullPath(path);
        if (!MediaFormats.TryGetKind(full, out var kind))
        {
            return null;
        }

        var existing = _data.Items.FirstOrDefault(i => string.Equals(i.Path, full, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            return existing;
        }

        var item = new LibraryItem(Guid.NewGuid().ToString("N"), full, kind, DateTimeOffset.UtcNow);
        _data.Items.Add(item);
        store.Save(_data);
        added = true;
        return item;
    }

    /// <summary>Marks or unmarks an item as favourite. Returns the updated item, or null if the id is unknown.</summary>
    public LibraryItem? SetFavorite(string id, bool favorite)
    {
        var index = _data.Items.FindIndex(i => i.Id == id);
        if (index < 0)
        {
            return null;
        }

        if (_data.Items[index].Favorite != favorite)
        {
            _data.Items[index] = _data.Items[index] with { Favorite = favorite };
            store.Save(_data);
        }

        return _data.Items[index];
    }

    public bool Remove(string id)
    {
        var removed = _data.Items.RemoveAll(i => i.Id == id) > 0;
        if (removed)
        {
            store.Save(_data);
        }

        return removed;
    }
}
