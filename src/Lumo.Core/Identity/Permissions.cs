namespace Lumo.Core.Identity;

/// <param name="AdminOnly">Yalnızca sistem yöneticisi rolleri alabilir; bayi rolüne atanamaz.</param>
public sealed record PermissionInfo(string Name, string Group, string Label, bool AdminOnly = false);

public static class Permissions
{
    public const string ResellersView = "resellers.view", ResellersCreate = "resellers.create", ResellersUpdate = "resellers.update",
        ResellersDelete = "resellers.delete", ResellersResetPassword = "resellers.reset-password", ResellersSwitch = "resellers.switch";
    public const string ProfileView = "profile.view", ProfileUpdate = "profile.update";
    public const string UsersView = "users.view", UsersCreate = "users.create", UsersUpdate = "users.update",
        UsersDelete = "users.delete", UsersSetPassword = "users.set-password";
    public const string RolesView = "roles.view", RolesCreate = "roles.create", RolesUpdate = "roles.update", RolesDelete = "roles.delete";

    public const string BuildingsView = "buildings.view", BuildingsCreate = "buildings.create", BuildingsUpdate = "buildings.update", BuildingsDelete = "buildings.delete";
    public const string FlatsCreate = "flats.create", FlatsUpdate = "flats.update", FlatsDelete = "flats.delete";
    public const string MetersCreate = "meters.create", MetersUpdate = "meters.update", MetersDelete = "meters.delete", MetersSetIndex = "meters.set-index", MetersImport = "meters.import";
    public const string ModemsView = "modems.view", ModemsManage = "modems.manage", ModemsUnknown = "modems.unknown", ReadingsStart = "readings.start";
    public const string TermsView = "terms.view", TermsCreate = "terms.create", TermsApprove = "terms.approve", TermsRevert = "terms.revert", TermsDelete = "terms.delete", CostsManage = "costs.manage";
    public const string ReportsView = "reports.view", EventsView = "events.view", AuditView = "audit.view";

    public static readonly IReadOnlyList<PermissionInfo> All =
    [
        new(ResellersView, "Bayiler", "Bayileri görme", true),
        new(ResellersCreate, "Bayiler", "Bayi ekleme", true),
        new(ResellersUpdate, "Bayiler", "Bayi düzenleme", true),
        new(ResellersDelete, "Bayiler", "Bayi silme", true),
        new(ResellersResetPassword, "Bayiler", "Bayi şifresini sıfırlama", true),
        new(ResellersSwitch, "Bayiler", "Bayi hesabına geçme", true),
        new(BuildingsView, "Binalar", "Bina, daire ve sayaçları görme"),
        new(BuildingsCreate, "Binalar", "Bina ve site ekleme"),
        new(BuildingsUpdate, "Binalar", "Bina ve site düzenleme"),
        new(BuildingsDelete, "Binalar", "Bina ve site silme"),
        new(FlatsCreate, "Daireler", "Daire ekleme"),
        new(FlatsUpdate, "Daireler", "Daire düzenleme"),
        new(FlatsDelete, "Daireler", "Daire silme"),
        new(MetersCreate, "Sayaçlar", "Sayaç ekleme"),
        new(MetersUpdate, "Sayaçlar", "Sayaç düzenleme, değiştirme ve paylaşım tipi"),
        new(MetersSetIndex, "Sayaçlar", "Elle endeks girme"),
        new(MetersDelete, "Sayaçlar", "Sayaç silme"),
        new(MetersImport, "Sayaçlar", "Excel ile daire, sayaç ve endeks aktarma"),
        new(ModemsView, "Modemler", "Modemleri ve durumlarını görme"),
        new(ModemsManage, "Modemler", "Modem ekleme, düzenleme, taşıma ve silme"),
        new(ReadingsStart, "Modemler", "Okuma başlatma ve durdurma"),
        new(TermsView, "Dönemler", "Dönem ve faturaları görme, PDF ve Excel alma"),
        new(TermsCreate, "Dönemler", "Dönem ve devir dönemi oluşturma"),
        new(TermsApprove, "Dönemler", "Dönem onaylama"),
        new(TermsRevert, "Dönemler", "Dönem onayını geri alma"),
        new(TermsDelete, "Dönemler", "Onaysız dönemi silme"),
        new(CostsManage, "Dönemler", "Ek giderleri düzenleme"),
        new(ReportsView, "İzleme", "Bina raporlarını görme"),
        new(EventsView, "İzleme", "Modem ve okuma olaylarını görme"),
        new(AuditView, "İzleme", "Kullanıcı işlemlerinin kaydını görme"),
        new(ModemsUnknown, "Modemler", "Kayıtsız modem denemelerini görme", true),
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
    /// <summary>Bayi hesabına geçmemiş sistem yöneticisi. Bayinin işini ancak o bayinin hesabına geçince yapar; tek istisna modem silmedir (ekleme ve taşıma hesap ister).</summary>
    private static readonly string[] AdminAreas = ["resellers.", "users.", "roles.", ModemsView, ModemsManage, ModemsUnknown, EventsView, AuditView];
    public static readonly IReadOnlySet<string> ForAdmin = All.Where(x => AdminAreas.Any(a => x.Name.StartsWith(a))).Select(x => x.Name).ToHashSet();
}
