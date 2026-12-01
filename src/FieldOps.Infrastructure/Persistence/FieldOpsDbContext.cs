using FieldOps.Domain.Events;
using FieldOps.Domain.Notifications;
using FieldOps.Domain.Users;
using Microsoft.EntityFrameworkCore;

namespace FieldOps.Infrastructure.Persistence;

public class FieldOpsDbContext(DbContextOptions<FieldOpsDbContext> options) : DbContext(options)
{
    public DbSet<FieldEvent> Events => Set<FieldEvent>();
    public DbSet<EventStatusHistory> StatusHistory => Set<EventStatusHistory>();
    public DbSet<EventNote> EventNotes => Set<EventNote>();
    public DbSet<User> Users => Set<User>();
    public DbSet<PushSubscription> PushSubscriptions => Set<PushSubscription>();

    // SQL Server returns DateTime with Kind=Unspecified; force UTC so JSON gets a 'Z' and clients convert correctly.
    protected override void ConfigureConventions(ModelConfigurationBuilder c) =>
        c.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();

    private sealed class UtcDateTimeConverter() : Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTime, DateTime>(
        v => v.ToUniversalTime(), v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<FieldEvent>(e =>
        {
            e.ToTable("Events");
            e.HasKey(x => x.Id);
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.Property(x => x.Description).HasMaxLength(2000);
            e.Property(x => x.Source).HasMaxLength(100).IsRequired();
            e.Property(x => x.Location).HasMaxLength(300);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Priority).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.RowVersion).IsRowVersion();      // optimistic concurrency
            e.HasIndex(x => x.ExternalId).IsUnique();          // idempotent ingestion enforced by the DB
            e.HasIndex(x => new { x.AssignedTechnicianId, x.Status });
            e.Metadata.FindNavigation(nameof(FieldEvent.History))!.SetPropertyAccessMode(PropertyAccessMode.Field);
            e.HasMany(x => x.History).WithOne().HasForeignKey(h => h.EventId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<EventStatusHistory>(h =>
        {
            h.ToTable("EventStatusHistory");
            h.HasKey(x => x.Id);
            h.Property(x => x.FromStatus).HasConversion<string>().HasMaxLength(30);
            h.Property(x => x.ToStatus).HasConversion<string>().HasMaxLength(30);
            h.Property(x => x.ActorName).HasMaxLength(100);
            h.Property(x => x.Note).HasMaxLength(500);
        });

        b.Entity<EventNote>(n =>
        {
            n.ToTable("EventNotes");
            n.HasKey(x => x.Id);
            n.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
            n.Property(x => x.AuthorName).HasMaxLength(100);
            n.Property(x => x.Text).HasMaxLength(1000);
            n.HasIndex(x => x.EventId);
        });

        b.Entity<User>(u =>
        {
            u.ToTable("Users");
            u.HasIndex(x => x.Username).IsUnique();
            u.Property(x => x.Username).HasMaxLength(100).IsRequired();
            u.Property(x => x.Role).HasConversion<string>().HasMaxLength(20);
        });

        b.Entity<PushSubscription>(p =>
        {
            p.ToTable("PushSubscriptions");
            p.HasIndex(x => x.Endpoint).IsUnique();
            p.Property(x => x.Endpoint).HasMaxLength(500);
            p.HasIndex(x => x.UserId);
        });
    }
}
