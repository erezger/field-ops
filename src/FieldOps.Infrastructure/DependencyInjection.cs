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
    public static IServiceCollection AddInfrastructure(this IServiceCollection s, string connectionString)
    {
        s.AddDbContext<FieldOpsDbContext>(o => o.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure()));
        s.AddScoped<IEventRepository, EventRepository>();
        s.AddScoped<IUserRepository, UserRepository>();
        s.AddScoped<IPushSubscriptionRepository, PushSubscriptionRepository>();
        s.AddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>();
        s.AddSingleton<IPushNotifier, StubPushNotifier>();
        s.AddScoped<IEventService, EventService>();
        return s;
    }

    /// <summary>Dev convenience: creates schema and seeds demo users. Replace with EF migrations for production.</summary>
    public static async Task InitializeDatabaseAsync(this IServiceProvider sp, CancellationToken ct = default)
    {
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FieldOpsDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        await db.Database.EnsureCreatedAsync(ct);
        if (await db.Users.AnyAsync(ct)) return;

        db.Users.AddRange(
            new User { Username = "dispatcher1", DisplayName = "Dana Dispatcher", Role = UserRole.Dispatcher, PasswordHash = hasher.Hash("Disp@12345") },
            new User { Username = "tech1", DisplayName = "Tom Technician", Role = UserRole.Technician, PasswordHash = hasher.Hash("Tech@12345") },
            new User { Username = "tech2", DisplayName = "Tali Technician", Role = UserRole.Technician, PasswordHash = hasher.Hash("Tech@12345") });
        await db.SaveChangesAsync(ct);
    }
}
