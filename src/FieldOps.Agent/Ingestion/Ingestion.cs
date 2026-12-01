using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace FieldOps.Agent.Ingestion;

public class AgentOptions
{
    public string ServerBaseUrl { get; set; } = "http://localhost:5199";
    public string ServerAgentKey { get; set; } = "";
    public string OutboxPath { get; set; } = "outbox.db";
    public List<SourceConfig> Sources { get; set; } = [];
}

/// <summary>One registered external source: its name, secret and the adapter used to parse its payloads.</summary>
public class SourceConfig
{
    public string Name { get; set; } = "";
    public string ApiKey { get; set; } = "";
    public string Adapter { get; set; } = "generic";
}

public interface ISourceAuthenticator
{
    SourceConfig? Authenticate(string sourceName, string providedKey);
}

public class ConfigSourceAuthenticator(IOptions<AgentOptions> options) : ISourceAuthenticator
{
    public SourceConfig? Authenticate(string sourceName, string providedKey)
    {
        var src = options.Value.Sources.FirstOrDefault(s => string.Equals(s.Name, sourceName, StringComparison.OrdinalIgnoreCase));
        if (src is null || string.IsNullOrEmpty(providedKey)) return null;
        var a = SHA256.HashData(Encoding.UTF8.GetBytes(providedKey));
        var b = SHA256.HashData(Encoding.UTF8.GetBytes(src.ApiKey));
        return CryptographicOperations.FixedTimeEquals(a, b) ? src : null;   // constant-time
    }
}
