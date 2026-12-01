using System.Text.Json;
using FieldOps.Agent.Adapters;
using FieldOps.Agent.Forwarding;
using FieldOps.Agent.Ingestion;
using FieldOps.Agent.Outbox;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<AgentOptions>(builder.Configuration.GetSection("Agent"));

// Adapters are discovered through DI: to add a new source type, implement ISourceAdapter and register it here.
builder.Services.AddSingleton<ISourceAdapter, GenericJsonAdapter>();
builder.Services.AddSingleton<ISourceAdapter, SensorAdapter>();
builder.Services.AddSingleton<AdapterRegistry>();
builder.Services.AddSingleton<ISourceAuthenticator, ConfigSourceAuthenticator>();

builder.Services.AddSingleton<IOutbox, SqliteOutbox>();
builder.Services.AddHttpClient<IServerClient, HttpServerClient>();
builder.Services.AddHostedService<OutboxForwarder>();

var app = builder.Build();

/// <summary>
/// Public face of the Agent. Any external source POSTs here with its own key:
///   POST /ingest/{sourceName}     header: X-Source-Key
/// The event is written to the durable outbox BEFORE we answer 202, so an accepted event
/// survives Agent restarts and central-server outages.
/// </summary>
app.MapPost("/ingest/{source}", async (string source, HttpRequest req, JsonElement body,
    ISourceAuthenticator auth, AdapterRegistry adapters, IOutbox outbox, CancellationToken ct) =>
{
    var src = auth.Authenticate(source, req.Headers["X-Source-Key"].ToString());
    if (src is null) return Results.Unauthorized();

    var adapter = adapters.Get(src.Adapter);
    if (adapter is null) return Results.Problem($"Adapter '{src.Adapter}' is not registered", statusCode: 500);

    AgentEvent evt;
    try { evt = adapter.Normalize(src.Name, body); }
    catch (FormatException ex) { return Results.BadRequest(new { error = ex.Message }); }

    await outbox.EnqueueAsync(evt, ct);
    return Results.Accepted(value: new { evt.ExternalId });
});

app.MapGet("/health", async (IOutbox outbox, CancellationToken ct) =>
    Results.Ok(new { status = "ok", pending = await outbox.CountPendingAsync(ct) }));

app.Run();
