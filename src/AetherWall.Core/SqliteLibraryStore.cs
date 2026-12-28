using System.Globalization;
using Microsoft.Data.Sqlite;

namespace AetherWall.Core;

public sealed record WallpaperGroup(string Id, string Name, DateTimeOffset CreatedUtc);

/// <summary>
/// SQLite-backed wallpaper library with collections (WAL mode, AOT-compatible, no reflection).
/// Automatically imports items from a legacy library.json when the database is created empty.
/// </summary>
public sealed class SqliteLibraryStore
{
    private readonly string _connectionString;

    public SqliteLibraryStore(string dbPath, string? legacyJsonPath = null)
    {
        DbPath = dbPath;
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString();

        // La importación de library.json es de una sola vez: solo al crear la base de datos.
        // Si no, al vaciar la biblioteca volverían los fondos borrados.
        var isNew = !File.Exists(dbPath);
        InitializeSchema();
        if (isNew && legacyJsonPath is not null)
        {
            MigrateLegacyJsonIfEmpty(legacyJsonPath);
        }
    }

    public string DbPath { get; }

    public List<LibraryItem> LoadItems()
    {
        var items = new List<LibraryItem>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, path, kind, added_utc, favorite FROM items ORDER BY added_utc ASC;";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var id = reader.GetString(0);
            var path = reader.GetString(1);
            var kind = Enum.TryParse<WallpaperKind>(reader.GetString(2), ignoreCase: true, out var parsed)
                ? parsed
                : WallpaperKind.Image;
            var added = DateTimeOffset.TryParse(reader.GetString(3), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto)
                ? dto
                : DateTimeOffset.UtcNow;
            var favorite = reader.GetInt64(4) != 0;
            items.Add(new LibraryItem(id, path, kind, added) { Favorite = favorite });
        }

        return items;
    }

    public List<WallpaperGroup> LoadCollections()
    {
        var list = new List<WallpaperGroup>();
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, name, created_utc FROM collections ORDER BY name COLLATE NOCASE ASC;";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var id = reader.GetString(0);
            var name = reader.GetString(1);
            var created = DateTimeOffset.TryParse(reader.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto)
                ? dto
                : DateTimeOffset.UtcNow;
            list.Add(new WallpaperGroup(id, name, created));
        }

        return list;
    }

    public Dictionary<string, HashSet<string>> LoadMemberships()
    {
        var map = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT collection_id, item_id FROM collection_items;";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var colId = reader.GetString(0);
            var itemId = reader.GetString(1);
            if (!map.TryGetValue(colId, out var set))
            {
                set = new HashSet<string>(StringComparer.Ordinal);
                map[colId] = set;
            }

            set.Add(itemId);
        }

        return map;
    }

    public void InsertItem(LibraryItem item)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT OR IGNORE INTO items (id, path, kind, added_utc, favorite)
            VALUES ($id, $path, $kind, $added, $fav);
            """;
        cmd.Parameters.AddWithValue("$id", item.Id);
        cmd.Parameters.AddWithValue("$path", item.Path);
        cmd.Parameters.AddWithValue("$kind", item.Kind.ToString());
        cmd.Parameters.AddWithValue("$added", item.AddedUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$fav", item.Favorite ? 1 : 0);
        cmd.ExecuteNonQuery();
    }

    public void UpdateFavorite(string id, bool favorite)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE items SET favorite = $fav WHERE id = $id;";
        cmd.Parameters.AddWithValue("$fav", favorite ? 1 : 0);
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public void DeleteItem(string id)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM items WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public void InsertCollection(WallpaperGroup collection)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT OR IGNORE INTO collections (id, name, created_utc)
            VALUES ($id, $name, $created);
            """;
        cmd.Parameters.AddWithValue("$id", collection.Id);
        cmd.Parameters.AddWithValue("$name", collection.Name);
        cmd.Parameters.AddWithValue("$created", collection.CreatedUtc.ToString("O", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    public void DeleteCollection(string collectionId)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM collections WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", collectionId);
        cmd.ExecuteNonQuery();
    }

    public void AddMembership(string collectionId, string itemId)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT OR IGNORE INTO collection_items (collection_id, item_id)
            VALUES ($cid, $iid);
            """;
        cmd.Parameters.AddWithValue("$cid", collectionId);
        cmd.Parameters.AddWithValue("$iid", itemId);
        cmd.ExecuteNonQuery();
    }

    public void RemoveMembership(string collectionId, string itemId)
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM collection_items WHERE collection_id = $cid AND item_id = $iid;";
        cmd.Parameters.AddWithValue("$cid", collectionId);
        cmd.Parameters.AddWithValue("$iid", itemId);
        cmd.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON;";
        pragma.ExecuteNonQuery();
        return conn;
    }

    private void InitializeSchema()
    {
        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode = WAL;
            CREATE TABLE IF NOT EXISTS items (
                id TEXT PRIMARY KEY,
                path TEXT NOT NULL UNIQUE COLLATE NOCASE,
                kind TEXT NOT NULL,
                added_utc TEXT NOT NULL,
                favorite INTEGER NOT NULL DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS collections (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL UNIQUE COLLATE NOCASE,
                created_utc TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS collection_items (
                collection_id TEXT NOT NULL,
                item_id TEXT NOT NULL,
                PRIMARY KEY (collection_id, item_id),
                FOREIGN KEY (collection_id) REFERENCES collections(id) ON DELETE CASCADE,
                FOREIGN KEY (item_id) REFERENCES items(id) ON DELETE CASCADE
            );
            """;
        cmd.ExecuteNonQuery();
    }

    private void MigrateLegacyJsonIfEmpty(string legacyJsonPath)
    {
        if (!File.Exists(legacyJsonPath))
        {
            return;
        }

        using var conn = Open();
        using (var countCmd = conn.CreateCommand())
        {
            countCmd.CommandText = "SELECT COUNT(*) FROM items;";
            if (Convert.ToInt64(countCmd.ExecuteScalar(), CultureInfo.InvariantCulture) > 0)
            {
                return;
            }
        }

        var legacy = Stores.Library(legacyJsonPath).Load();
        if (legacy.Items.Count == 0)
        {
            return;
        }

        using var tx = conn.BeginTransaction();
        foreach (var item in legacy.Items)
        {
            using var insert = conn.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT OR IGNORE INTO items (id, path, kind, added_utc, favorite)
                VALUES ($id, $path, $kind, $added, $fav);
                """;
            insert.Parameters.AddWithValue("$id", item.Id);
            insert.Parameters.AddWithValue("$path", item.Path);
            insert.Parameters.AddWithValue("$kind", item.Kind.ToString());
            insert.Parameters.AddWithValue("$added", item.AddedUtc.ToString("O", CultureInfo.InvariantCulture));
            insert.Parameters.AddWithValue("$fav", item.Favorite ? 1 : 0);
            insert.ExecuteNonQuery();
        }

        tx.Commit();
    }
}
