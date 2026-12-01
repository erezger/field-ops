using FieldOps.Application.Abstractions;
using FieldOps.Application.Events;
using FieldOps.Domain.Users;
using FieldOps.Infrastructure.Notifications;
using FieldOps.Infrastructure.Persistence;
using FieldOps.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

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
        await db.Database.MigrateAsync(ct);
        if (await db.Users.AnyAsync(ct)) return;

        db.Users.AddRange(
            new User { Username = "dispatcher1", DisplayName = "Dana Dispatcher", Role = UserRole.Dispatcher, PasswordHash = hasher.Hash("Disp@12345") },
            new User { Username = "tech1", DisplayName = "Tom Technician", Role = UserRole.Technician, PasswordHash = hasher.Hash("Tech@12345") },
            new User { Username = "tech2", DisplayName = "Tali Technician", Role = UserRole.Technician, PasswordHash = hasher.Hash("Tech@12345") });
        await db.SaveChangesAsync(ct);
    }
}
