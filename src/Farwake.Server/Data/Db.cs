using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Farwake.Server.Data;

public sealed class AppUser : IdentityUser;

public sealed class WorldRow
{
    public required string Id { get; set; }
    public required string Name { get; set; }
    public required string HostUserId { get; set; }
    public bool Sandbox { get; set; }
    /// <summary>Which fixture a sandbox came from, so it can be restored.</summary>
    public string? Fixture { get; set; }
    public DateTime CreatedUtc { get; set; }
    /// <summary>World time BaseWorldMs happened at wall time BaseWallMs. Everything else follows from the speed.</summary>
    public long BaseWorldMs { get; set; }
    public long BaseWallMs { get; set; }
    public int Speed { get; set; } = 1;
    public bool Paused { get; set; }
    public long Version { get; set; }
    /// <summary>Set when its host closed it. A closed world stands still and is hidden, and can be opened again. Nothing is deleted.</summary>
    public DateTime? ClosedUtc { get; set; }
    public required string StateJson { get; set; }
}

public sealed class MemberRow { public required string WorldId { get; set; } public required string UserId { get; set; } public required string PlayerId { get; set; } public DateTime JoinedUtc { get; set; } }

public sealed class InviteRow
{
    public required string Id { get; set; }
    public required string WorldId { get; set; }
    /// <summary>SHA-256 of the token. The token itself is shown once and never stored.</summary>
    public required string TokenHash { get; set; }
    /// <summary>Set when the invitation is for one named seat of a sandbox.</summary>
    public string? SeatId { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime ExpiresUtc { get; set; }
    public DateTime? RevokedUtc { get; set; }
    public int MaxUses { get; set; }
    public int Uses { get; set; }
}

public sealed class ReceiptRow { public required string WorldId { get; set; } public required string PlayerId { get; set; } public required string CommandId { get; set; } public required string PayloadHash { get; set; } public required string ResultJson { get; set; } public DateTime AtUtc { get; set; } }
public sealed class ReportRow { public required string WorldId { get; set; } public required string Id { get; set; } public required string Kind { get; set; } public long AtMs { get; set; } public string? SiteId { get; set; } public required string Title { get; set; } public required string BodyJson { get; set; } }
public sealed class ReportReaderRow { public required string WorldId { get; set; } public required string ReportId { get; set; } public required string PlayerId { get; set; } }
public sealed class NoticeRow { public long Id { get; set; } public required string WorldId { get; set; } public required string PlayerId { get; set; } public long AtMs { get; set; } public required string Kind { get; set; } public required string Text { get; set; } public string? SiteId { get; set; } public string? ReportId { get; set; } public string? FleetId { get; set; } }
public sealed class LedgerRow { public long Id { get; set; } public required string WorldId { get; set; } public long AtMs { get; set; } public required string Kind { get; set; } public string? PlayerId { get; set; } public string? SiteId { get; set; } public string? FleetId { get; set; } public required string Text { get; set; } }

/// <summary>A copy of a sandbox taken before it was restored to its opening position.</summary>
public sealed class ArchiveRow { public long Id { get; set; } public required string WorldId { get; set; } public DateTime AtUtc { get; set; } public required string StateJson { get; set; } }

public sealed class Db(DbContextOptions<Db> options) : IdentityDbContext<AppUser>(options)
{
    public DbSet<WorldRow> Worlds => Set<WorldRow>();
    public DbSet<MemberRow> Members => Set<MemberRow>();
    public DbSet<InviteRow> Invites => Set<InviteRow>();
    public DbSet<ReceiptRow> Receipts => Set<ReceiptRow>();
    public DbSet<ReportRow> Reports => Set<ReportRow>();
    public DbSet<ReportReaderRow> ReportReaders => Set<ReportReaderRow>();
    public DbSet<NoticeRow> Notices => Set<NoticeRow>();
    public DbSet<LedgerRow> Ledger => Set<LedgerRow>();
    public DbSet<ArchiveRow> Archives => Set<ArchiveRow>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        b.Entity<MemberRow>(e => { e.HasKey(x => new { x.WorldId, x.UserId }); e.HasIndex(x => new { x.WorldId, x.PlayerId }).IsUnique(); });
        b.Entity<InviteRow>().HasIndex(x => x.TokenHash).IsUnique();
        b.Entity<ReceiptRow>().HasKey(x => new { x.WorldId, x.PlayerId, x.CommandId });
        b.Entity<ReportRow>().HasKey(x => new { x.WorldId, x.Id });
        b.Entity<ReportReaderRow>(e => { e.HasKey(x => new { x.WorldId, x.PlayerId, x.ReportId }); });
        b.Entity<NoticeRow>().HasIndex(x => new { x.WorldId, x.PlayerId, x.Id });
        b.Entity<LedgerRow>().HasIndex(x => new { x.WorldId, x.Id });
    }
}

public sealed class DbFactory : Microsoft.EntityFrameworkCore.Design.IDesignTimeDbContextFactory<Db>
{
    public Db CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<Db>().UseSqlite("Data Source=design.db").Options);
}
