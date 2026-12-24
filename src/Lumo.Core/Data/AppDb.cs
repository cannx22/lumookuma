using System.Linq.Expressions;
using Lumo.Core.Common;
using Lumo.Core.Identity;
using Lumo.Core.Metering;
using Lumo.Core.Properties;
using Lumo.Core.Resellers;
using Lumo.Core.Terms;
using Microsoft.EntityFrameworkCore;

namespace Lumo.Core.Data;

public class AppDb(DbContextOptions<AppDb> options, AccessScope scope, TimeProvider clock) : DbContext(options)
{
    // Filtrelerin her sorguda güncel değeri okuması için DbContext üyesi olmalı.
    private bool ScopeAll => scope.IsAll;
    private Guid? ScopeResellerId => scope.ResellerId;

    private const string Turkish = "tr-x-icu";

    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<Reseller> Resellers => Set<Reseller>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<Site> Sites => Set<Site>();
    public DbSet<Building> Buildings => Set<Building>();
    public DbSet<Flat> Flats => Set<Flat>();
    public DbSet<Meter> Meters => Set<Meter>();
    public DbSet<Reading> Readings => Set<Reading>();
    public DbSet<MeterReplacement> MeterReplacements => Set<MeterReplacement>();
    public DbSet<Modem> Modems => Set<Modem>();
    public DbSet<UnknownModem> UnknownModems => Set<UnknownModem>();
    public DbSet<ReadingBatch> ReadingBatches => Set<ReadingBatch>();
    public DbSet<ReadingJob> ReadingJobs => Set<ReadingJob>();
    public DbSet<DeviceEvent> DeviceEvents => Set<DeviceEvent>();
    public DbSet<BillingTerm> Terms => Set<BillingTerm>();
    public DbSet<TermInvoice> TermInvoices => Set<TermInvoice>();
    public DbSet<ExtraCost> ExtraCosts => Set<ExtraCost>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>(e =>
        {
            e.Property(x => x.FullName).UseCollation(Turkish);
            e.HasIndex(x => x.Email).IsUnique().HasFilter("deleted_at is null");
            e.HasOne(x => x.Role).WithMany().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Reseller).WithMany().HasForeignKey(x => x.ResellerId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_users_kind", "(kind = 1 and reseller_id is null) or (kind = 2 and reseller_id is not null)"));
            e.HasQueryFilter(x => x.DeletedAt == null && (ScopeAll || x.ResellerId == ScopeResellerId && ScopeResellerId != null));
        });
        b.Entity<Role>(e =>
        {
            e.HasIndex(x => new { x.ResellerId, x.Name }).IsUnique().AreNullsDistinct(false);
            e.HasOne<Reseller>().WithMany().HasForeignKey(x => x.ResellerId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Permissions).WithOne().HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Cascade);
            e.HasQueryFilter(x => ScopeAll || x.ResellerId == ScopeResellerId && ScopeResellerId != null);
        });
        b.Entity<RolePermission>(e =>
        {
            e.ToTable("role_permissions");
            e.HasKey(x => new { x.RoleId, x.Permission });
        });
        b.Entity<Session>(e =>
        {
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Reseller>().WithMany().HasForeignKey(x => x.ActingResellerId).OnDelete(DeleteBehavior.SetNull);
        });
        b.Entity<PasswordResetToken>(e =>
        {
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<Reseller>(e =>
        {
            e.Property(x => x.Name).UseCollation(Turkish);
            // Onaysız başvuru ad tutmaz: aynı adı yazan yabancı ne gerçek firmayı engelleyebilir ne de adın kayıtlı olduğunu öğrenebilir.
            e.HasIndex(x => x.Name).IsUnique().HasFilter("deleted_at is null and approved_at is not null");
            e.HasOne(x => x.Parent).WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
            e.OwnsOne(x => x.Smtp);
            e.OwnsOne(x => x.Sms);
            e.OwnsOne(x => x.Package);
            e.Navigation(x => x.Package).IsRequired();
            e.Navigation(x => x.Smtp).IsRequired();
            e.Navigation(x => x.Sms).IsRequired();
            e.HasQueryFilter(x => x.DeletedAt == null && (ScopeAll || x.Id == ScopeResellerId));
        });
        b.Entity<AuditLog>(e =>
        {
            e.HasIndex(x => new { x.ResellerId, x.CreatedAt });
            e.HasQueryFilter(x => ScopeAll || x.ResellerId == ScopeResellerId && ScopeResellerId != null);
        });

        b.Entity<PackageChange>().ToTable("package_changes");
        b.Entity<Site>(e =>
        {
            e.Property(x => x.Name).UseCollation(Turkish);
            e.HasIndex(x => new { x.ResellerId, x.Name }).IsUnique().HasFilter("deleted_at is null");
        });
        b.Entity<Building>(e =>
        {
            e.Property(x => x.Name).UseCollation(Turkish);
            e.HasIndex(x => new { x.ResellerId, x.SiteId, x.Name }).IsUnique().AreNullsDistinct(false).HasFilter("deleted_at is null");
            e.HasOne(x => x.Site).WithMany().HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.Restrict);
        });
        b.HasSequence<int>("subscriber_nos").StartsAt(1_000_001);
        b.Entity<Flat>(e =>
        {
            e.Property(x => x.SubscriberNo).HasDefaultValueSql("nextval('subscriber_nos')");
            e.HasIndex(x => x.SubscriberNo).IsUnique();
            e.HasIndex(x => new { x.BuildingId, x.SortKey }).IsUnique().HasFilter("deleted_at is null");
            e.HasOne(x => x.Building).WithMany(x => x.Flats).HasForeignKey(x => x.BuildingId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Meter>(e =>
        {
            e.Ignore(x => x.Usage);
            // Aynı anda gelen iki değişiklikten (kullanıcı ve modem okuması) ikincisi eskisinin üstüne sessizce yazamaz.
            e.Property(x => x.Version).IsRowVersion();
            e.HasOne<Modem>().WithMany().HasForeignKey(x => x.ReachedByModemId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.BuildingId, x.Number }).IsUnique().HasFilter("deleted_at is null");
            e.HasOne(x => x.Flat).WithMany(x => x.Meters).HasForeignKey(x => x.FlatId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Building>().WithMany().HasForeignKey(x => x.BuildingId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Reading>(e =>
        {
            e.HasIndex(x => new { x.MeterId, x.At });
            e.HasOne<Meter>().WithMany().HasForeignKey(x => x.MeterId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<MeterReplacement>().HasOne<Meter>().WithMany().HasForeignKey(x => x.MeterId).OnDelete(DeleteBehavior.Restrict);

        b.Entity<Modem>(e =>
        {
            e.HasIndex(x => x.Imei).IsUnique().HasFilter("deleted_at is null");
            e.HasOne(x => x.Building).WithMany().HasForeignKey(x => x.BuildingId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<UnknownModem>().HasKey(x => x.Imei);
        b.Entity<ReadingBatch>(e =>
        {
            e.HasIndex(x => new { x.BuildingId, x.CreatedAt });
            e.HasOne<Building>().WithMany().HasForeignKey(x => x.BuildingId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<ReadingJob>(e =>
        {
            e.Property(x => x.Version).IsRowVersion();
            e.HasIndex(x => x.MeterId).IsUnique().HasFilter("status in (0, 1)").HasDatabaseName("ix_reading_jobs_open_meter");
            e.HasIndex(x => new { x.BuildingId, x.Status });
            e.HasOne<ReadingBatch>().WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Meter>().WithMany().HasForeignKey(x => x.MeterId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Modem>().WithMany().HasForeignKey(x => x.ModemId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<BillingTerm>(e =>
        {
            e.ToTable("terms");
            e.Property(x => x.Version).IsRowVersion();
            e.OwnsOne(x => x.Parameters);
            e.OwnsOne(x => x.Summary);
            e.Navigation(x => x.Parameters).IsRequired();
            e.Navigation(x => x.Summary).IsRequired();
            Json(e.Property(x => x.ExtraCosts));
            e.HasIndex(x => new { x.BuildingId, x.CreatedAt });
            // Bir binada en çok bir onaysız dönem olabilir.
            e.HasIndex(x => x.BuildingId).IsUnique().HasFilter("approved_at is null and deleted_at is null").HasDatabaseName("ix_terms_pending");
            e.HasOne<Building>().WithMany().HasForeignKey(x => x.BuildingId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Invoices).WithOne().HasForeignKey(x => x.TermId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Meters).WithOne().HasForeignKey(x => x.TermId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<TermInvoice>(e =>
        {
            Json(e.Property(x => x.Detail));
            e.HasOne<Flat>().WithMany().HasForeignKey(x => x.FlatId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<TermMeter>(e =>
        {
            e.ToTable("term_meters");
            e.Ignore(x => x.Usage);
            e.HasOne<Meter>().WithMany().HasForeignKey(x => x.MeterId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<ExtraCost>().HasOne<Building>().WithMany().HasForeignKey(x => x.BuildingId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<DeviceEvent>().HasIndex(x => new { x.ResellerId, x.CreatedAt });

        foreach (var type in b.Model.GetEntityTypes().Where(t => typeof(IResellerOwned).IsAssignableFrom(t.ClrType)).ToList())
            typeof(AppDb).GetMethod(nameof(ApplyOwnedFilter), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .MakeGenericMethod(type.ClrType).Invoke(this, [b]);
    }

    /// <summary>Kaydetme çağrısına dahil edilir; işlem başarısızsa kayıt da oluşmaz.</summary>
    public void Audit(string action, Guid? targetId = null, string? detail = null, Guid? resellerId = null) =>
        AuditLogs.Add(new AuditLog { Action = action, TargetId = targetId, Detail = detail, UserId = scope.UserId, ResellerId = scope.ResellerId ?? resellerId });

    /// <summary>Hiç değişmeyen ayrıntılar (fatura kalemleri gibi) tek sütunda saklanır.</summary>
    private static void Json<T>(Microsoft.EntityFrameworkCore.Metadata.Builders.PropertyBuilder<T> p) where T : class => p.HasColumnType("jsonb")
        .HasConversion(v => System.Text.Json.JsonSerializer.Serialize(v, JsonOptions), v => System.Text.Json.JsonSerializer.Deserialize<T>(v, JsonOptions)!,
            new Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer<T>((x, y) => ReferenceEquals(x, y), x => x.GetHashCode(), x => x));
    private static readonly System.Text.Json.JsonSerializerOptions JsonOptions = new() { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    private void ApplyOwnedFilter<T>(ModelBuilder b) where T : class, IResellerOwned
    {
        Expression<Func<T, bool>> owned = x => ScopeAll || x.ResellerId == ScopeResellerId;
        if (typeof(ISoftDelete).IsAssignableFrom(typeof(T)))
        {
            var p = owned.Parameters[0];
            var alive = Expression.Equal(Expression.Property(p, nameof(ISoftDelete.DeletedAt)), Expression.Constant(null, typeof(DateTime?)));
            owned = Expression.Lambda<Func<T, bool>>(Expression.AndAlso(alive, owned.Body), p);
        }
        b.Entity<T>().HasQueryFilter(owned);
        b.Entity<T>().HasIndex(nameof(IResellerOwned.ResellerId));
        b.Entity<T>().HasOne(typeof(Reseller)).WithMany().HasForeignKey(nameof(IResellerOwned.ResellerId)).OnDelete(DeleteBehavior.Restrict);
    }

    public override Task<int> SaveChangesAsync(bool acceptAll, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        foreach (var e in ChangeTracker.Entries())
        {
            if (e.State is EntityState.Unchanged or EntityState.Detached) continue;
            if (e is { State: EntityState.Added, Entity: Entity added } && added.CreatedAt == default) added.CreatedAt = now;
            if (e is { State: EntityState.Added or EntityState.Modified, Entity: ISearchable se }) se.SearchText = SearchFold.Join(se.SearchParts());
            GuardScope(e.Entity, e.State);
        }
        return base.SaveChangesAsync(acceptAll, ct);
    }

    /// <summary>Son savunma: sorgu filtresi bir yerde atlansa bile başka bayinin kaydı yazılamaz.</summary>
    private void GuardScope(object entity, EntityState state)
    {
        if (scope.IsAll) return;
        var (applies, owner) = entity switch
        {
            IResellerOwned o => (true, (Guid?)o.ResellerId),
            User u => (true, u.ResellerId),
            Role r => (true, r.ResellerId),
            AuditLog a => (true, a.ResellerId),
            Reseller r => (true, state == EntityState.Modified ? r.Id : null),
            _ => (false, null)
        };
        if (applies && (owner is null || owner != scope.ResellerId))
            throw new InvalidOperationException($"Bayi kapsamı dışında yazma engellendi: {entity.GetType().Name}");
    }
}
