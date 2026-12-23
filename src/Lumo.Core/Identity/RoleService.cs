using Lumo.Core.Common;
using Lumo.Core.Data;
using Microsoft.EntityFrameworkCore;

namespace Lumo.Core.Identity;

public sealed record RoleDto(Guid Id, string Name, bool IsSystem, IReadOnlyList<string> Permissions, int UserCount);
public sealed record SaveRole(string? Name, List<string>? Permissions);

public sealed class RoleService(AppDb db, CurrentUser current)
{
    private IReadOnlySet<string> Assignable => current.ResellerId is null ? Permissions.ForAdmin : Permissions.ForReseller;
    private IQueryable<Role> Mine => db.Roles.Where(x => x.ResellerId == current.ResellerId);

    public IEnumerable<PermissionInfo> Catalog() => Permissions.All.Where(x => Assignable.Contains(x.Name));

    public async Task<IReadOnlyList<RoleDto>> ListAsync(CancellationToken ct)
    {
        var list = await Mine.OrderByDescending(x => x.IsSystem).ThenBy(x => x.Name)
            .Select(x => new { x.Id, x.Name, x.IsSystem, P = x.Permissions.Select(p => p.Permission).ToList(), Users = db.Users.Count(u => u.RoleId == x.Id) }).ToListAsync(ct);
        return list.Select(x => new RoleDto(x.Id, x.Name, x.IsSystem, x.IsSystem ? [.. Assignable.Order()] : x.P, x.Users)).ToList();
    }

    public async Task<Guid> CreateAsync(SaveRole input, CancellationToken ct)
    {
        var (name, permissions) = Validate(input);
        var role = new Role { ResellerId = current.ResellerId, Name = name };
        role.Permissions = permissions.Select(p => new RolePermission { RoleId = role.Id, Permission = p }).ToList();
        current.RequireCanManage(role);
        db.Roles.Add(role);
        db.Audit("role.create", role.Id, name);
        await db.SaveChangesAsync(ct);
        return role.Id;
    }

    public async Task UpdateAsync(Guid id, SaveRole input, CancellationToken ct)
    {
        var role = await FindEditableAsync(id, ct);
        var (name, permissions) = Validate(input);
        current.RequireCanManage(new Role { Name = name, Permissions = permissions.Select(p => new RolePermission { Permission = p }).ToList() });
        role.Name = name;
        role.Permissions.RemoveAll(p => !permissions.Contains(p.Permission));
        foreach (var p in permissions.Where(p => role.Permissions.All(x => x.Permission != p)).ToList())
            role.Permissions.Add(new RolePermission { RoleId = role.Id, Permission = p });
        db.Audit("role.update", id, name);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var role = await FindEditableAsync(id, ct);
        if (await db.Users.AnyAsync(x => x.RoleId == id, ct))
            throw AppException.Conflict("role_in_use", "Bu role bağlı kullanıcılar var. Önce onlara başka bir rol verin.");
        // Silinmiş kullanıcılar geçmiş için saklanır ve zaten giriş yapamaz; rol bağları kurulum rolüne taşınır.
        if (await db.Users.IgnoreQueryFilters().AnyAsync(x => x.RoleId == id, ct))
        {
            var system = await Mine.Where(x => x.IsSystem).Select(x => x.Id).FirstAsync(ct);
            await db.Users.IgnoreQueryFilters().Where(x => x.RoleId == id && x.DeletedAt != null).ExecuteUpdateAsync(s => s.SetProperty(x => x.RoleId, system), ct);
        }
        db.Roles.Remove(role);
        db.Audit("role.delete", id, role.Name);
        await db.SaveChangesAsync(ct);
    }

    private async Task<Role> FindEditableAsync(Guid id, CancellationToken ct)
    {
        var role = await Mine.Include(x => x.Permissions).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw AppException.NotFound("Rol");
        if (role.IsSystem) throw AppException.Rule("system_role", "Yönetici rolü değiştirilemez ve silinemez.");
        current.RequireCanManage(role);
        return role;
    }

    private (string, HashSet<string>) Validate(SaveRole input)
    {
        var v = new Validator();
        var name = v.Required("name", input.Name, 100, 2);
        var permissions = (input.Permissions ?? []).ToHashSet();
        v.Check(permissions.All(Assignable.Contains), "permissions", "Geçersiz yetki seçimi.");
        v.ThrowIfInvalid();
        return (name, permissions);
    }
}
