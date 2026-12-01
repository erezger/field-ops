using System.Net;
using FieldOps.Agent.Adapters;
using FieldOps.Agent.Ingestion;
using FieldOps.Agent.Outbox;
using Microsoft.Extensions.Options;

namespace FieldOps.Agent.Forwarding;

public enum SendResult { Delivered, RetryLater, Rejected }

public interface IServerClient
{
    Task<SendResult> SendAsync(AgentEvent e, CancellationToken ct);
}

public class HttpServerClient(HttpClient http, IOptions<AgentOptions> options, ILogger<HttpServerClient> log) : IServerClient
{
    public async Task<SendResult> SendAsync(AgentEvent e, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(options.Value.ServerBaseUrl), "/api/ingest/events"))
            { Content = JsonContent.Create(e) };
            req.Headers.Add("X-Agent-Key", options.Value.ServerAgentKey);
            using var res = await http.SendAsync(req, ct);
            if (res.IsSuccessStatusCode) return SendResult.Delivered;           // 200 also for duplicates (idempotent)
            // 4xx (except 408/429) means the event itself is invalid or we are not authorised: retrying will not help.
            if ((int)res.StatusCode is >= 400 and < 500 && res.StatusCode is not (HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests))
            {
                log.LogError("Server rejected event {Id} with {Status}", e.ExternalId, (int)res.StatusCode);
                return SendResult.Rejected;
            }
            return SendResult.RetryLater;                                       // 5xx / 408 / 429
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            log.LogWarning("Server unreachable ({Message}); event {Id} stays in the outbox", ex.Message, e.ExternalId);
            return SendResult.RetryLater;
        }
    }
}

/// <summary>Background loop that drains the outbox with exponential backoff + jitter.</summary>
public class OutboxForwarder(IOutbox outbox, IServerClient client, ILogger<OutboxForwarder> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                var due = await outbox.GetDueAsync(50, stop);
                foreach (var item in due)
                {
                    var result = await client.SendAsync(item.Event, stop);
                    switch (result)
                    {
                        case SendResult.Delivered:
                            await outbox.MarkSentAsync(item.Id, stop);
                            log.LogInformation("Forwarded event {Id}", item.Id);
                            break;
                        case SendResult.Rejected:
                            // Poison message: dropped from the queue (logged). Production: move to a dead-letter table.
                            await outbox.MarkSentAsync(item.Id, stop);
                            break;
                        default:
                            var attempts = item.Attempts + 1;
                            var delay = TimeSpan.FromSeconds(Math.Min(60, Math.Pow(2, attempts)) + Random.Shared.NextDouble());
                            await outbox.MarkFailedAsync(item.Id, attempts, DateTime.UtcNow + delay, stop);
                            break;
                    }
                }
                await Task.Delay(due.Count == 0 ? TimeSpan.FromMilliseconds(500) : TimeSpan.FromMilliseconds(50), stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
            catch (Exception ex)
            {
                log.LogError(ex, "Outbox forwarder iteration failed");
                await Task.Delay(TimeSpan.FromSeconds(2), stop);
            }
        }
    }
}
