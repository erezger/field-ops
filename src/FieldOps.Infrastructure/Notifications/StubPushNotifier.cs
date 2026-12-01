using FieldOps.Application.Abstractions;
using FieldOps.Domain.Users;
using Microsoft.Extensions.Logging;

namespace FieldOps.Infrastructure.Notifications;

/// <summary>
/// STUB. Production implementation: load subscriptions via IPushSubscriptionRepository and send
/// VAPID-signed Web Push messages (e.g. with the WebPush library), delete subscriptions on HTTP 404/410.
/// Kept behind IPushNotifier so the application layer is unaffected when it is implemented.
/// </summary>
public class StubPushNotifier(ILogger<StubPushNotifier> log) : IPushNotifier
{
    public Task NotifyUserAsync(Guid userId, string title, string body, string url, CancellationToken ct)
    {
        log.LogInformation("[PUSH-STUB] user={UserId} title={Title} url={Url}", userId, title, url);
        return Task.CompletedTask;
    }

    public Task NotifyRoleAsync(UserRole role, string title, string body, string url, CancellationToken ct)
    {
        log.LogInformation("[PUSH-STUB] role={Role} title={Title} url={Url}", role, title, url);
        return Task.CompletedTask;
    }
}
