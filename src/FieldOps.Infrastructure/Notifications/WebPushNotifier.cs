using System.Text.Json;
using FieldOps.Application.Abstractions;
using FieldOps.Domain.Notifications;
using FieldOps.Domain.Users;
using Microsoft.Extensions.Logging;
using WebPush;
using PushSubscription = WebPush.PushSubscription;

namespace FieldOps.Infrastructure.Notifications;

public class PushOptions
{
    public string Subject { get; set; } = "mailto:admin@example.com";
    public string PublicKey { get; set; } = "";
    public string PrivateKey { get; set; } = "";
    public bool IsConfigured => !string.IsNullOrWhiteSpace(PublicKey) && !string.IsNullOrWhiteSpace(PrivateKey);
}

/// <summary>
/// Web Push (RFC 8030 / VAPID RFC 8292) for users with NO live connection (browser closed).
/// Sends one encrypted message per stored subscription; subscriptions the push service reports as
/// gone (404/410) are deleted. Failures never propagate: the event is already committed.
/// </summary>
public class WebPushNotifier(PushOptions options, IPushSubscriptionRepository subs, ILogger<WebPushNotifier> log) : IPushNotifier
{
    private readonly WebPushClient _client = new();
    private readonly VapidDetails _vapid = new(options.Subject, options.PublicKey, options.PrivateKey);

    public async Task NotifyUserAsync(Guid userId, string title, string body, string url, CancellationToken ct) =>
        await SendAsync(await subs.ListForUserAsync(userId, ct), title, body, url, ct);

    public async Task NotifyRoleAsync(UserRole role, string title, string body, string url, CancellationToken ct) =>
        await SendAsync(await subs.ListForRoleAsync(role, ct), title, body, url, ct);

    private async Task SendAsync(IReadOnlyList<Domain.Notifications.PushSubscription> targets, string title, string body, string url, CancellationToken ct)
    {
        if (targets.Count == 0) return;
        var payload = JsonSerializer.Serialize(new { title, body, url });
        foreach (var s in targets)
        {
            try
            {
                await _client.SendNotificationAsync(new PushSubscription(s.Endpoint, s.P256dh, s.Auth), payload, _vapid, ct);
            }
            catch (WebPushException ex) when ((int)ex.StatusCode is 404 or 410)
            {
                await subs.RemoveAsync(s.Endpoint, ct);   // expired / unsubscribed
                log.LogInformation("Removed expired push subscription for user {UserId}", s.UserId);
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "Push to user {UserId} failed", s.UserId);
            }
        }
    }
}
