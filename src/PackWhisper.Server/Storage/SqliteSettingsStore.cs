using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using PackWhisper.Core.Settings;

namespace PackWhisper.Server.Storage;

/// <summary>
/// Settings profiles (O4) in the local SQLite database. Each profile is one JSON document,
/// so adding a setting needs no schema migration. Never stores packet contents (H3).
/// </summary>
public sealed class SqliteSettingsStore : ISettingsStore, IDisposable
{
    private const int SchemaVersion = 1;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly SqliteConnection _connection;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public SqliteSettingsStore(string connectionString)
    {
        _connection = new SqliteConnection(connectionString);
        _connection.Open();
        Migrate();
    }

    public static SqliteSettingsStore OpenFile(string path) =>
        new(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadWriteCreate }.ToString());

    public static SqliteSettingsStore OpenInMemory() => new("Data Source=:memory:");

    public static JsonSerializerOptions SerializerOptions => Json;

    private void Migrate()
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        var version = Convert.ToInt32(command.ExecuteScalar());
        if (version >= SchemaVersion) return;

        // Version 1: profiles + key/value metadata. Later stages add tables (bookmarks, badges,
        // lesson progress ...) as new migration steps here.
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS settings_profiles (
                name TEXT PRIMARY KEY,
                json TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS app_meta (
                key TEXT PRIMARY KEY,
                value TEXT NOT NULL
            );
            INSERT OR IGNORE INTO app_meta(key, value) VALUES ('active_profile', 'default');
            PRAGMA user_version = 1;
            """;
        command.ExecuteNonQuery();
    }

    public async Task<string> GetActiveProfileAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try { return GetActiveProfile(); }
        finally { _lock.Release(); }
    }

    public async Task SetActiveProfileAsync(string profile, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profile);
        await _lock.WaitAsync(ct);
        try
        {
            using var command = _connection.CreateCommand();
            command.CommandText = "INSERT OR REPLACE INTO app_meta(key, value) VALUES ('active_profile', $p);";
            command.Parameters.AddWithValue("$p", profile);
            command.ExecuteNonQuery();
        }
        finally { _lock.Release(); }
    }

    public async Task<IReadOnlyList<string>> ListProfilesAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            using var command = _connection.CreateCommand();
            command.CommandText = "SELECT name FROM settings_profiles ORDER BY name;";
            using var reader = command.ExecuteReader();
            var names = new List<string>();
            while (reader.Read()) names.Add(reader.GetString(0));
            if (!names.Contains(ISettingsStore.DefaultProfile)) names.Insert(0, ISettingsStore.DefaultProfile);
            return names;
        }
        finally { _lock.Release(); }
    }

    public async Task<bool> DeleteProfileAsync(string profile, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(profile) || profile == ISettingsStore.DefaultProfile) return false;
        await _lock.WaitAsync(ct);
        try
        {
            using var command = _connection.CreateCommand();
            command.CommandText = "DELETE FROM settings_profiles WHERE name = $p;";
            command.Parameters.AddWithValue("$p", profile);
            var removed = command.ExecuteNonQuery() > 0;
            if (removed && GetActiveProfile() == profile)
            {
                command.CommandText = "INSERT OR REPLACE INTO app_meta(key, value) VALUES ('active_profile', $d);";
                command.Parameters.Clear();
                command.Parameters.AddWithValue("$d", ISettingsStore.DefaultProfile);
                command.ExecuteNonQuery();
            }
            return removed;
        }
        finally { _lock.Release(); }
    }

    public async Task<AppSettings> LoadAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            using var command = _connection.CreateCommand();
            command.CommandText = "SELECT json FROM settings_profiles WHERE name = $p;";
            command.Parameters.AddWithValue("$p", GetActiveProfile());
            if (command.ExecuteScalar() is not string json) return AppSettings.Defaults;
            try
            {
                return (JsonSerializer.Deserialize<AppSettings>(json, Json) ?? AppSettings.Defaults).Normalize();
            }
            catch (JsonException)
            {
                return AppSettings.Defaults; // corrupt row: never block start-up
            }
        }
        finally { _lock.Release(); }
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                INSERT INTO settings_profiles(name, json, updated_at) VALUES ($p, $j, $t)
                ON CONFLICT(name) DO UPDATE SET json = excluded.json, updated_at = excluded.updated_at;
                """;
            command.Parameters.AddWithValue("$p", GetActiveProfile());
            command.Parameters.AddWithValue("$j", JsonSerializer.Serialize(settings.Normalize(), Json));
            command.Parameters.AddWithValue("$t", DateTimeOffset.UtcNow.ToString("O"));
            command.ExecuteNonQuery();
        }
        finally { _lock.Release(); }
    }

    /// <summary>True once the active profile has been saved at least once (first start detection).</summary>
    public bool HasSavedSettings()
    {
        _lock.Wait();
        try
        {
            using var command = _connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM settings_profiles WHERE name = $p;";
            command.Parameters.AddWithValue("$p", GetActiveProfile());
            return Convert.ToInt64(command.ExecuteScalar()) > 0;
        }
        finally { _lock.Release(); }
    }

    public async Task<AppSettings> ResetAsync(CancellationToken ct = default)
    {
        await SaveAsync(AppSettings.Defaults, ct);
        return AppSettings.Defaults;
    }

    private string GetActiveProfile()
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT value FROM app_meta WHERE key = 'active_profile';";
        return command.ExecuteScalar() as string ?? ISettingsStore.DefaultProfile;
    }

    public void Dispose()
    {
        _connection.Dispose();
        _lock.Dispose();
    }
}
