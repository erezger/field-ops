using FieldOps.Application.Abstractions;
using FieldOps.Application.Events;
using FieldOps.Domain.Users;
using FieldOps.Infrastructure.Notifications;
using FieldOps.Infrastructure.Persistence;
using FieldOps.Infrastructure.Security;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FieldOps.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection s, string connectionString, PushOptions push)
    {
        s.AddSingleton(push);
        // Real Web Push when VAPID keys are configured; otherwise log-only stub so the app still runs.
        if (push.IsConfigured) s.AddScoped<IPushNotifier, WebPushNotifier>();
        else s.AddSingleton<IPushNotifier, StubPushNotifier>();
        s.AddDbContext<FieldOpsDbContext>(o => o.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure()));
        s.AddScoped<IEventRepository, EventRepository>();
        s.AddScoped<IUserRepository, UserRepository>();
        s.AddScoped<IPushSubscriptionRepository, PushSubscriptionRepository>();
        s.AddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>();
        s.AddScoped<IEventService, EventService>();
        return s;
    }

    /// <summary>Applies EF migrations and seeds demo users (development convenience; production seeds/migrates in the pipeline).</summary>
    public static async Task InitializeDatabaseAsync(this IServiceProvider sp, CancellationToken ct = default)
    {
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FieldOpsDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        var log = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("FieldOps.Startup");

        // SQL Server (especially in Docker, after a reboot) can take minutes to accept connections. Instead of
        // crashing on the first failures, wait for it (up to ~3 minutes); anything that is not a connectivity
        // problem (bad migration, bad config) still fails immediately.
        const int maxAttempts = 36;
        for (var attempt = 1; ; attempt++)
        {
            try { await db.Database.MigrateAsync(ct); break; }
            catch (Exception ex) when (attempt < maxAttempts && (ex is DbException || ex is RetryLimitExceededException || ex.InnerException is DbException))
            {
                log.LogWarning("Database not reachable yet (attempt {Attempt}/{Max}): {Message}", attempt, maxAttempts, ex.GetBaseException().Message);
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
            }
        }
        if (await db.Users.AnyAsync(ct)) return;

        db.Users.AddRange(
            new User { Username = "dispatcher1", DisplayName = "Dana Dispatcher", Role = UserRole.Dispatcher, PasswordHash = hasher.Hash("Disp@12345") },
            new User { Username = "tech1", DisplayName = "Tom Technician", Role = UserRole.Technician, PasswordHash = hasher.Hash("Tech@12345") },
            new User { Username = "tech2", DisplayName = "Tali Technician", Role = UserRole.Technician, PasswordHash = hasher.Hash("Tech@12345") });
        await db.SaveChangesAsync(ct);
    }
}
