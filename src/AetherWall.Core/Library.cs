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
