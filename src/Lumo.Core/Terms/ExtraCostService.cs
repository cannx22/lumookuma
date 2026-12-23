using Lumo.Billing;
using Lumo.Core.Common;
using Lumo.Core.Data;
using Lumo.Core.Identity;
using Microsoft.EntityFrameworkCore;

namespace Lumo.Core.Terms;

public sealed record ExtraCostDto(Guid Id, string Description, decimal Amount, ExtraCostSharing Sharing, bool IsRecurring, bool IsEnabled, IReadOnlyList<Guid> FlatIds);
public sealed record SaveExtraCost(string? Description, decimal Amount, ExtraCostSharing Sharing, bool IsRecurring, bool IsEnabled, IReadOnlyList<Guid>? FlatIds);

public sealed class ExtraCostService(AppDb db, CurrentUser current)
{
    public async Task<IReadOnlyList<ExtraCostDto>> ListAsync(Guid buildingId, CancellationToken ct)
    {
        await RequireBuildingAsync(buildingId, ct);
        return await db.ExtraCosts.Where(x => x.BuildingId == buildingId).OrderByDescending(x => x.IsEnabled).ThenByDescending(x => x.CreatedAt)
            .Select(x => new ExtraCostDto(x.Id, x.Description, x.Amount, x.Sharing, x.IsRecurring, x.IsEnabled, x.FlatIds)).ToListAsync(ct);
    }

    public async Task<Guid> CreateAsync(Guid buildingId, SaveExtraCost input, CancellationToken ct)
    {
        await RequireBuildingAsync(buildingId, ct);
        var c = new ExtraCost { ResellerId = current.RequireReseller(), BuildingId = buildingId, Description = "" };
        await ApplyAsync(c, input, ct);
        db.Add(c);
        await db.SaveChangesAsync(ct);
        return c.Id;
    }

    public async Task UpdateAsync(Guid id, SaveExtraCost input, CancellationToken ct)
    {
        await ApplyAsync(await FindAsync(id, ct), input, ct);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var c = await FindAsync(id, ct);
        c.DeletedAt = DateTime.UtcNow;
        db.Audit("cost.delete", id, $"{c.Description}: {c.Amount}");
        await db.SaveChangesAsync(ct);
    }

    private async Task<ExtraCost> FindAsync(Guid id, CancellationToken ct) => await db.ExtraCosts.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Gider");
    private async Task RequireBuildingAsync(Guid id, CancellationToken ct) { if (!await db.Buildings.AnyAsync(x => x.Id == id, ct)) throw AppException.NotFound("Bina"); }

    private async Task ApplyAsync(ExtraCost c, SaveExtraCost input, CancellationToken ct)
    {
        var v = new Validator();
        c.Description = v.Required("description", input.Description, 200);
        v.Check(input.Amount is > 0 and < 100_000_000, "amount", "Sıfırdan büyük bir tutar girin.");
        v.Check(Enum.IsDefined(input.Sharing), "sharing", "Dağıtım şekli seçin.");
        var flats = (input.FlatIds ?? []).Distinct().ToList();
        v.Check(flats.Count == 0 || await db.Flats.CountAsync(x => x.BuildingId == c.BuildingId && flats.Contains(x.Id), ct) == flats.Count, "flatIds", "Seçilen dairelerden biri artık yok. Seçimi yenileyin.");
        v.ThrowIfInvalid();
        (c.Amount, c.Sharing, c.IsRecurring, c.IsEnabled, c.FlatIds) = (input.Amount, input.Sharing, input.IsRecurring, input.IsEnabled, flats);
    }
}
