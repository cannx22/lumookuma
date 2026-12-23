namespace Lumo.Core.Identity;

/// <param name="AdminOnly">Yalnızca sistem yöneticisi rolleri alabilir; bayi rolüne atanamaz.</param>
public sealed record PermissionInfo(string Name, string Group, string Label, bool AdminOnly = false);

public static class Permissions
{
    public const string ResellersView = "resellers.view", ResellersCreate = "resellers.create", ResellersUpdate = "resellers.update",
        ResellersDelete = "resellers.delete", ResellersSwitch = "resellers.switch";
    public const string ProfileView = "profile.view", ProfileUpdate = "profile.update";
    public const string UsersView = "users.view", UsersCreate = "users.create", UsersUpdate = "users.update",
        UsersDelete = "users.delete", UsersSetPassword = "users.set-password";
    public const string RolesView = "roles.view", RolesCreate = "roles.create", RolesUpdate = "roles.update", RolesDelete = "roles.delete";

    public static readonly IReadOnlyList<PermissionInfo> All =
    [
        new(ResellersView, "Bayiler", "Bayileri görme", true),
        new(ResellersCreate, "Bayiler", "Bayi ekleme", true),
        new(ResellersUpdate, "Bayiler", "Bayi düzenleme", true),
        new(ResellersDelete, "Bayiler", "Bayi silme", true),
        new(ResellersSwitch, "Bayiler", "Bayi hesabına geçme", true),
        new(ProfileView, "Bayi bilgileri", "Kendi bayi bilgilerini görme"),
        new(ProfileUpdate, "Bayi bilgileri", "Kendi bayi bilgilerini düzenleme"),
        new(UsersView, "Kullanıcılar", "Kullanıcıları görme"),
        new(UsersCreate, "Kullanıcılar", "Kullanıcı ekleme"),
        new(UsersUpdate, "Kullanıcılar", "Kullanıcı düzenleme ve rol atama"),
        new(UsersDelete, "Kullanıcılar", "Kullanıcı silme"),
        new(UsersSetPassword, "Kullanıcılar", "Kullanıcıya şifre belirleme"),
        new(RolesView, "Roller", "Rolleri görme"),
        new(RolesCreate, "Roller", "Rol ekleme"),
        new(RolesUpdate, "Roller", "Rol ve yetki düzenleme"),
        new(RolesDelete, "Roller", "Rol silme"),
    ];

    public static readonly IReadOnlySet<string> ForReseller = All.Where(x => !x.AdminOnly).Select(x => x.Name).ToHashSet();
    /// <summary>Bayi hesabına geçmemiş sistem yöneticisi: kendi bayisi olmadığı için profil yetkileri yoktur.</summary>
    public static readonly IReadOnlySet<string> ForAdmin = All.Where(x => !x.Name.StartsWith("profile.")).Select(x => x.Name).ToHashSet();
}
