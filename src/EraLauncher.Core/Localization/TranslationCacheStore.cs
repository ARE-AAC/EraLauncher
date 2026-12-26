using EraLauncher.Core.Config;
using Microsoft.Data.Sqlite;

namespace EraLauncher.Core.Localization;

public sealed class TranslationCacheStore
{
    private readonly string _connection;
    public TranslationCacheStore(AppPaths paths)
    {
        Directory.CreateDirectory(paths.CacheDir);
        _connection = new SqliteConnectionStringBuilder {
            DataSource = LocalFiles.Child(paths.CacheDir, "translations.sqlite"), Pooling = false
        }.ToString();
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "CREATE TABLE IF NOT EXISTS strings (domain TEXT, hash TEXT, value TEXT NOT NULL, PRIMARY KEY(domain,hash))";
        cmd.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }

    public Dictionary<string, string> Lookup(string domain, IEnumerable<string> sources)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT value FROM strings WHERE domain=$d AND hash=$h";
        cmd.Parameters.AddWithValue("$d", domain);
        var hash = cmd.Parameters.Add("$h", SqliteType.Text);
        var hits = new Dictionary<string, string>();
        foreach (var s in sources.Distinct())
        {
            hash.Value = LocalFiles.Hash(s);
            if (cmd.ExecuteScalar() is string text && PlaceholderShield.Matches(s, text)) hits[s] = text;
        }
        return hits;
    }

    public void Save(string domain, Dictionary<string, string> translations)
    {
        if (translations.Count == 0) return;
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT OR REPLACE INTO strings VALUES ($d,$h,$v)";
        cmd.Parameters.AddWithValue("$d", domain);
        var hash = cmd.Parameters.Add("$h", SqliteType.Text);
        var value = cmd.Parameters.Add("$v", SqliteType.Text);
        foreach (var (s, text) in translations)
        {
            if (text == s || string.IsNullOrWhiteSpace(text) || !PlaceholderShield.Matches(s, text)) continue;
            hash.Value = LocalFiles.Hash(s);
            value.Value = text;
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }
}
