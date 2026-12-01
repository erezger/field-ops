using System.Text.Json;

namespace FieldOps.Agent.Adapters;

/// <summary>Normalised event the Agent forwards to the server (same shape as the server's ingest contract).</summary>
public record AgentEvent(Guid ExternalId, string Title, string Description, string Source,
    string? Location, string Priority, DateTime OccurredAtUtc);

/// <summary>
/// Translates a source-specific payload into <see cref="AgentEvent"/>. This is THE extension point:
/// connecting a new source type = one class + one DI line + one config entry. Nothing else changes.
/// </summary>
public interface ISourceAdapter
{
    string Name { get; }
    AgentEvent Normalize(string sourceName, JsonElement payload);
}

public class AdapterRegistry(IEnumerable<ISourceAdapter> adapters)
{
    private readonly Dictionary<string, ISourceAdapter> _map =
        adapters.ToDictionary(a => a.Name, StringComparer.OrdinalIgnoreCase);
    public ISourceAdapter? Get(string name) => _map.GetValueOrDefault(name);
}

internal static class Json
{
    public static string? Str(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
}

/// <summary>Accepts { title, description?, location?, priority?, eventId? } - for manual reports / simple systems.</summary>
public class GenericJsonAdapter : ISourceAdapter
{
    public string Name => "generic";

    public AgentEvent Normalize(string sourceName, JsonElement p)
    {
        var title = p.Str("title");
        if (string.IsNullOrWhiteSpace(title)) throw new FormatException("'title' is required");
        // If the source supplies its own id we reuse it, so the SOURCE's retries are idempotent as well.
        var id = Guid.TryParse(p.Str("eventId"), out var g) ? g : Guid.NewGuid();
        return new AgentEvent(id, title.Trim(), p.Str("description") ?? "", sourceName, p.Str("location"),
            p.Str("priority") ?? "Normal", DateTime.UtcNow);
    }
}

/// <summary>Example second adapter for sensors: { deviceId, reading, severity, site }.</summary>
public class SensorAdapter : ISourceAdapter
{
    public string Name => "sensor";

    public AgentEvent Normalize(string sourceName, JsonElement p)
    {
        var device = p.Str("deviceId") ?? throw new FormatException("'deviceId' is required");
        var severity = p.Str("severity") ?? "Normal";
        return new AgentEvent(Guid.NewGuid(), $"Sensor alert: {device}", $"Reading: {p.Str("reading") ?? "n/a"}",
            sourceName, p.Str("site"), severity, DateTime.UtcNow);
    }
}
