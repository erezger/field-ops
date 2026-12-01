using System.Text.Json;
using FieldOps.Agent.Adapters;
using FieldOps.Agent.Ingestion;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace FieldOps.Agent.Outbox;

public record OutboxItem(Guid Id, AgentEvent Event, int Attempts);

public interface IOutbox
{
    Task EnqueueAsync(AgentEvent e, CancellationToken ct);
    Task<IReadOnlyList<OutboxItem>> GetDueAsync(int max, CancellationToken ct);
    Task MarkSentAsync(Guid id, CancellationToken ct);
    Task MarkFailedAsync(Guid id, int attempts, DateTime nextAttemptUtc, CancellationToken ct);
    Task<int> CountPendingAsync(CancellationToken ct);
}

/// <summary>
/// Durable store-and-forward queue on SQLite (WAL, synchronous=FULL). An event accepted from a source is on disk
/// before the source gets its 202, so neither an Agent crash nor a server outage loses it.
/// Delivery semantics are at-least-once; the server de-duplicates on ExternalId.
/// </summary>
public class SqliteOutbox : IOutbox
{
    private readonly string _cs;

    public SqliteOutbox(IOptions<AgentOptions> options)
    {
        _cs = new SqliteConnectionStringBuilder { DataSource = options.Value.OutboxPath }.ToString();
        using var c = Open();
        Exec(c, "PRAGMA journal_mode=WAL;");
        Exec(c, """
            CREATE TABLE IF NOT EXISTS outbox(
              id TEXT PRIMARY KEY, payload TEXT NOT NULL, attempts INTEGER NOT NULL DEFAULT 0,
              next_attempt_utc TEXT NOT NULL, created_utc TEXT NOT NULL);
            """);
    }

    private SqliteConnection Open()
    {
        var c = new SqliteConnection(_cs);
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "PRAGMA synchronous=FULL;";
        cmd.ExecuteNonQuery();
        return c;
    }

    private static void Exec(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static string Iso(DateTime d) => d.ToUniversalTime().ToString("o");

    public async Task EnqueueAsync(AgentEvent e, CancellationToken ct)
    {
        await using var c = Open();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT OR IGNORE INTO outbox(id,payload,attempts,next_attempt_utc,created_utc) VALUES($id,$p,0,$n,$n)";
        cmd.Parameters.AddWithValue("$id", e.ExternalId.ToString());
        cmd.Parameters.AddWithValue("$p", JsonSerializer.Serialize(e));
        cmd.Parameters.AddWithValue("$n", Iso(DateTime.UtcNow));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<OutboxItem>> GetDueAsync(int max, CancellationToken ct)
    {
        await using var c = Open();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id,payload,attempts FROM outbox WHERE next_attempt_utc <= $now ORDER BY created_utc LIMIT $max";
        cmd.Parameters.AddWithValue("$now", Iso(DateTime.UtcNow));
        cmd.Parameters.AddWithValue("$max", max);
        var list = new List<OutboxItem>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            list.Add(new OutboxItem(Guid.Parse(r.GetString(0)), JsonSerializer.Deserialize<AgentEvent>(r.GetString(1))!, r.GetInt32(2)));
        return list;
    }

    public async Task MarkSentAsync(Guid id, CancellationToken ct)
    {
        await using var c = Open();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM outbox WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id.ToString());
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task MarkFailedAsync(Guid id, int attempts, DateTime nextAttemptUtc, CancellationToken ct)
    {
        await using var c = Open();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE outbox SET attempts=$a, next_attempt_utc=$n WHERE id=$id";
        cmd.Parameters.AddWithValue("$a", attempts);
        cmd.Parameters.AddWithValue("$n", Iso(nextAttemptUtc));
        cmd.Parameters.AddWithValue("$id", id.ToString());
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<int> CountPendingAsync(CancellationToken ct)
    {
        await using var c = Open();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM outbox";
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
    }
}
