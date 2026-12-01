using FieldOps.Domain.Events;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FieldOps.Api.Controllers;

/// <summary>
/// DEMO / DEVELOPMENT TOOL - not part of the product requirements.
///
/// In the real system nobody creates events by hand: they arrive from external sources through the Agent.
/// To make the system demonstrable without curl, this endpoint lets a DISPATCHER play the role of an external
/// source. It does not write to the database. It sends the event to the real Agent (using that source's key,
/// which stays on the server and is never sent to the browser), so the complete flow is exercised:
///   UI -> this endpoint -> Agent (auth, adapter, outbox) -> /api/ingest/events -> DB -> SignalR -> dashboard.
///
/// Who may use it: Dispatchers only (technicians only handle events assigned to them and must never create events).
/// It is switched off with DevSimulator:Enabled=false (must be false in production); when off, the endpoints return 404.
/// </summary>
[ApiController, Route("api/dev"), Authorize(Policy = "Dispatcher")]
public class DevSimulatorController(IHttpClientFactory httpFactory, IConfiguration config, ILogger<DevSimulatorController> log) : ControllerBase
{
    public record SimulateRequest(string? Source, string? Title, string? Description, string? Location,
        string? Priority, string? DeviceId, string? Reading);

    private bool Enabled => config.GetValue<bool>("DevSimulator:Enabled");

    /// <summary>Lets the UI decide whether to show the simulator panel.</summary>
    [HttpGet("simulator")]
    public IActionResult Status() =>
        !Enabled ? NotFound() : Ok(new { enabled = true, sources = config.GetSection("DevSimulator:SourceKeys").GetChildren().Select(c => c.Key) });

    [HttpPost("simulate-event")]
    public async Task<IActionResult> Simulate(SimulateRequest r, CancellationToken ct)
    {
        if (!Enabled) return NotFound();

        var source = r.Source ?? "manual-report";
        var key = config[$"DevSimulator:SourceKeys:{source}"];
        if (string.IsNullOrEmpty(key)) return BadRequest(new { error = $"Unknown source '{source}'" });
        if (!Enum.TryParse<EventPriority>(r.Priority ?? "Normal", true, out var priority))
            return BadRequest(new { error = "Priority must be Low, Normal, High or Critical" });

        // Each source type has its own payload format, exactly as a real source would send it (see Agent adapters).
        object payload;
        if (source == "sensor-grid")
        {
            if (string.IsNullOrWhiteSpace(r.DeviceId)) return BadRequest(new { error = "DeviceId is required for sensor-grid" });
            payload = new { deviceId = r.DeviceId.Trim(), reading = r.Reading ?? "n/a", severity = priority.ToString(), site = r.Location };
        }
        else
        {
            if (string.IsNullOrWhiteSpace(r.Title)) return BadRequest(new { error = "Title is required" });
            if (r.Title.Length > 200) return BadRequest(new { error = "Title is too long (max 200)" });
            payload = new { title = r.Title.Trim(), description = r.Description, location = r.Location, priority = priority.ToString() };
        }

        var agentUrl = config["DevSimulator:AgentUrl"] ?? "http://localhost:5300";
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{agentUrl.TrimEnd('/')}/ingest/{source}") { Content = JsonContent.Create(payload) };
        req.Headers.Add("X-Source-Key", key);
        try
        {
            using var res = await httpFactory.CreateClient().SendAsync(req, ct);
            if (!res.IsSuccessStatusCode)
                return StatusCode(502, new { error = $"The Agent rejected the event ({(int)res.StatusCode})" });
        }
        catch (HttpRequestException ex)
        {
            log.LogWarning(ex, "Simulator could not reach the Agent at {Url}", agentUrl);
            return StatusCode(502, new { error = "The Agent is not reachable. Is it running (port 5300)?" });
        }
        return Accepted(new { message = "Sent to the Agent. It will appear on the dashboard in a moment." });
    }
}
