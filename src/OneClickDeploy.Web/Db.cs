using Microsoft.Data.Sqlite;

namespace OneClickDeploy.Web;

public record UserRow(long Id, string Username, string PasswordHash);

public record DeploymentRow(
    long Id, long UserId, string SiteName, string OriginalFile, string Mode, string Status,
    string? Url, string? Message, string? Log, string CreatedAt, string? FinishedAt,
    string? WebServer, string? Platform);

/// <summary>Thin SQLite data layer (users + deployment history/logs).</summary>
public class Db
{
    private readonly string _cs;
    private readonly object _logLock = new();

    private const string DeploymentColumns =
        "id, user_id, site_name, original_file, mode, status, url, message, log, created_at, finished_at, web_server, platform";

    public Db(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        _cs = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString();
        Init();
    }

    private SqliteConnection Open()
    {
        var c = new SqliteConnection(_cs);
        c.Open();
        return c;
    }

    private void Init()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS users(
              id INTEGER PRIMARY KEY AUTOINCREMENT,
              username TEXT NOT NULL UNIQUE COLLATE NOCASE,
              password_hash TEXT NOT NULL,
              created_at TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS deployments(
              id INTEGER PRIMARY KEY AUTOINCREMENT,
              user_id INTEGER NOT NULL REFERENCES users(id),
              site_name TEXT NOT NULL,
              original_file TEXT NOT NULL,
              zip_path TEXT NOT NULL,
              mode TEXT NOT NULL,
              status TEXT NOT NULL,
              url TEXT, message TEXT,
              log TEXT NOT NULL DEFAULT '',
              created_at TEXT NOT NULL,
              finished_at TEXT,
              web_server TEXT, platform TEXT);
            CREATE INDEX IF NOT EXISTS ix_dep_user ON deployments(user_id);
            CREATE INDEX IF NOT EXISTS ix_dep_site ON deployments(site_name);
            UPDATE deployments SET status='Failed', message='Interrupted by application restart',
              finished_at=datetime('now') WHERE status IN ('Queued','Running');
            """;
        cmd.ExecuteNonQuery();
    }

    // ---------------------------------------------------------------- users

    /// <returns>New user id, or -1 if the username is taken.</returns>
    public long CreateUser(string username, string passwordHash)
    {
        try
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "INSERT INTO users(username,password_hash,created_at) VALUES($u,$p,$t); SELECT last_insert_rowid();";
            cmd.Parameters.AddWithValue("$u", username);
            cmd.Parameters.AddWithValue("$p", passwordHash);
            cmd.Parameters.AddWithValue("$t", DateTime.UtcNow.ToString("o"));
            return (long)cmd.ExecuteScalar()!;
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            return -1;
        }
    }

    public UserRow? GetUser(string username)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, username, password_hash FROM users WHERE username=$u";
        cmd.Parameters.AddWithValue("$u", username);
        using var r = cmd.ExecuteReader();
        return r.Read() ? new UserRow(r.GetInt64(0), r.GetString(1), r.GetString(2)) : null;
    }

    // ---------------------------------------------------------------- deployments

    public long CreateDeployment(long userId, string siteName, string originalFile, string zipPath, string mode)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO deployments(user_id,site_name,original_file,zip_path,mode,status,created_at)
            VALUES($u,$s,$o,$z,$m,'Queued',$t); SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$u", userId);
        cmd.Parameters.AddWithValue("$s", siteName);
        cmd.Parameters.AddWithValue("$o", originalFile);
        cmd.Parameters.AddWithValue("$z", zipPath);
        cmd.Parameters.AddWithValue("$m", mode);
        cmd.Parameters.AddWithValue("$t", DateTime.UtcNow.ToString("o"));
        return (long)cmd.ExecuteScalar()!;
    }

    public long? SiteOwner(string siteName)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT user_id FROM deployments WHERE site_name=$s ORDER BY id LIMIT 1";
        cmd.Parameters.AddWithValue("$s", siteName);
        var o = cmd.ExecuteScalar();
        return o is null or DBNull ? null : (long)o;
    }

    public void SetRunning(long id) => Exec("UPDATE deployments SET status='Running' WHERE id=$id", ("$id", id));

    public void Finish(long id, bool success, string? url, string? message, string? webServer, string? platform) =>
        Exec("""
            UPDATE deployments SET status=$st, url=$u, message=$m, web_server=$w, platform=$p, finished_at=$t WHERE id=$id
            """,
            ("$id", id), ("$st", success ? "Successful" : "Failed"), ("$u", url), ("$m", message),
            ("$w", webServer), ("$p", platform), ("$t", DateTime.UtcNow.ToString("o")));

    public void AppendLog(long id, string line)
    {
        lock (_logLock)
            Exec("UPDATE deployments SET log = log || $l || char(10) WHERE id=$id", ("$id", id), ("$l", line));
    }

    public List<DeploymentRow> List(long userId)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT {DeploymentColumns.Replace("log,", "NULL,")} FROM deployments WHERE user_id=$u ORDER BY id DESC LIMIT 100";
        cmd.Parameters.AddWithValue("$u", userId);
        using var r = cmd.ExecuteReader();
        var list = new List<DeploymentRow>();
        while (r.Read()) list.Add(Map(r));
        return list;
    }

    public DeploymentRow? Get(long id, long userId)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT {DeploymentColumns} FROM deployments WHERE id=$id AND user_id=$u";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$u", userId);
        using var r = cmd.ExecuteReader();
        return r.Read() ? Map(r) : null;
    }

    public string? GetZipPath(long id)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT zip_path FROM deployments WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        return cmd.ExecuteScalar() as string;
    }

    public void Delete(long id) => Exec("DELETE FROM deployments WHERE id=$id", ("$id", id));

    private void Exec(string sql, params (string Name, object? Value)[] ps)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    private static string? S(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);

    private static DeploymentRow Map(SqliteDataReader r) => new(
        r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5),
        S(r, 6), S(r, 7), S(r, 8), r.GetString(9), S(r, 10), S(r, 11), S(r, 12));
}
