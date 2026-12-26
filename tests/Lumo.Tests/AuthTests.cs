using Microsoft.EntityFrameworkCore;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Lumo.Core.Common;
using Lumo.Core.Identity;

namespace Lumo.Tests;

public class AuthTests(Rig rig) : IClassFixture<Rig>
{
    private static object Login(string email, string password) => new { email, password };

    [Fact]
    public async Task Oturumsuz_ve_basliksiz_istek_reddedilir()
    {
        await rig.Anonymous().FailsAsync(HttpStatusCode.Unauthorized, "GET", "users");
        var admin = await rig.AdminAsync();
        var r = await admin.Http.PostAsJsonAsync("/api/v1/auth/logout", new { });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        await admin.GetAsync("auth/me");
        await admin.PostAsync("auth/logout");
        await admin.FailsAsync(HttpStatusCode.Unauthorized, "GET", "auth/me");
    }

    [Fact]
    public async Task Bes_hatali_denemede_hesap_sureli_kilitlenir()
    {
        var r = await rig.ResellerAsync();
        for (var i = 0; i < 5; i++) await rig.Anonymous().FailsAsync(HttpStatusCode.Unauthorized, "POST", "auth/login", Login(r.Email, "Yanlis-Sifre1"));
        await rig.Anonymous().FailsAsync(HttpStatusCode.Unauthorized, "POST", "auth/login", Login(r.Email, Rig.Password));
        rig.Clock.Advance(TimeSpan.FromMinutes(16));
        await rig.Anonymous().LoginAsync(r.Email, Rig.Password);
    }

    [Fact]
    public async Task Gecici_sifreyle_yalniz_sifre_degistirilebilir()
    {
        var created = await (await rig.AdminAsync()).PostAsync("resellers", Rig.ResellerBody());
        var c = await rig.Anonymous().LoginAsync(created["adminEmail"]!.GetValue<string>(), created["temporaryPassword"]!.GetValue<string>());
        var err = await c.FailsAsync(HttpStatusCode.Forbidden, "GET", "users");
        Assert.Equal("password_change_required", err["code"]!.GetValue<string>());
        await c.FailsAsync(HttpStatusCode.BadRequest, "POST", "auth/change-password", new { currentPassword = "Yanlis-Sifre1", newPassword = Rig.Password });
        await c.ChangePasswordAsync(created["temporaryPassword"]!.GetValue<string>(), Rig.Password);
        await c.GetAsync("users");
    }

    [Fact]
    public async Task Yonetici_bayi_sifresini_sifirlar_bayi_kendi_sifresini_belirler()
    {
        var (admin, r, other) = (await rig.AdminAsync(), await rig.ResellerAsync(), await rig.ResellerAsync());
        var staff = await r.Client.UserAsync(await r.Client.RoleAsync("Personel", "users.view"));
        for (var i = 0; i < 5; i++) await rig.Anonymous().FailsAsync(HttpStatusCode.Unauthorized, "POST", "auth/login", Login(r.Email, "Yanlis-Sifre1"));

        var reset = await admin.PostAsync($"resellers/{r.Id}/reset-password");
        var temp = reset["temporaryPassword"]!.GetValue<string>();
        Assert.Equal(r.Email, reset["adminEmail"]!.GetValue<string>());
        await r.Client.FailsAsync(HttpStatusCode.Unauthorized, "GET", "auth/me");
        await rig.Anonymous().FailsAsync(HttpStatusCode.Unauthorized, "POST", "auth/login", Login(r.Email, Rig.Password));

        // Kilitli hesap da açılır; geçici şifreyle yalnız şifre değiştirilebilir.
        var c = await rig.Anonymous().LoginAsync(r.Email, temp);
        Assert.Equal("password_change_required", (await c.FailsAsync(HttpStatusCode.Forbidden, "GET", "users"))["code"]!.GetValue<string>());
        await c.ChangePasswordAsync(temp, "Kendi-Sifrem7");
        await c.GetAsync("users");
        await rig.Anonymous().LoginAsync(r.Email, "Kendi-Sifrem7");
        await rig.Anonymous().FailsAsync(HttpStatusCode.Unauthorized, "POST", "auth/login", Login(r.Email, temp));

        // Personel ve diğer bayi etkilenmez, şifre kayda yazılmaz.
        await staff.Client.GetAsync("users");
        await other.Client.GetAsync("auth/me");
        var log = await rig.DbAsync(s => s.UseAll(), db => db.AuditLogs.SingleAsync(x => x.Action == "reseller.reset-password" && x.TargetId == r.Id));
        Assert.DoesNotContain(temp, System.Text.Json.JsonSerializer.Serialize(log));
    }

    [Fact]
    public async Task Yetkili_epostasi_degisince_giris_epostasi_da_degisir()
    {
        var (admin, r, other) = (await rig.AdminAsync(), await rig.ResellerAsync(), await rig.ResellerAsync());
        string NewMail() => $"{Guid.NewGuid():N}@yeni.test";
        async Task<string> ContactAsync() => (await admin.GetAsync($"resellers/{r.Id}"))["contactEmail"]!.GetValue<string>();
        async Task SignsInAsync(string yes, string no)
        {
            await rig.Anonymous().LoginAsync(yes, Rig.Password);
            await rig.Anonymous().FailsAsync(HttpStatusCode.Unauthorized, "POST", "auth/login", Login(no, Rig.Password));
        }

        // Sistem yöneticisi değiştirir
        var body = Rig.ResellerBody();
        var first = NewMail();
        body["contactEmail"] = first;
        await admin.PutAsync($"resellers/{r.Id}", body);
        await SignsInAsync(first, r.Email);

        // Önceden ayrı düşmüş adres, kayıt yeniden kaydedilince düzelir
        await rig.DbAsync(s => s.UseAll(), db => db.Users.Where(x => x.Email == first).ExecuteUpdateAsync(s => s.SetProperty(x => x.Email, r.Email)));
        await admin.PutAsync($"resellers/{r.Id}", body);
        await SignsInAsync(first, r.Email);

        // Başkasının adresi alınamaz, hiçbir şey değişmez
        body["contactEmail"] = other.Email;
        Assert.NotNull((await admin.FailsAsync(HttpStatusCode.BadRequest, "PUT", $"resellers/{r.Id}", body))["fields"]!["contactEmail"]);
        Assert.Equal(first, await ContactAsync());

        // Bayi yöneticisi kendi bilgilerinden değiştirir; yalnız düzenleme yetkisi olanlar değiştiremez
        var second = NewMail();
        body["contactEmail"] = second;
        var staff = await r.Client.UserAsync(await r.Client.RoleAsync("Personel", "profile.view", "profile.update"));
        Assert.NotNull((await staff.Client.FailsAsync(HttpStatusCode.BadRequest, "PUT", "profile", body))["fields"]!["contactEmail"]);
        var editor = await admin.UserAsync(await admin.RoleAsync($"Düzenleyen {Guid.NewGuid():N}", "resellers.view", "resellers.update"));
        Assert.NotNull((await editor.Client.FailsAsync(HttpStatusCode.BadRequest, "PUT", $"resellers/{r.Id}", body))["fields"]!["contactEmail"]);
        await r.Client.PutAsync("profile", body);
        await SignsInAsync(second, first);
        await staff.Client.PutAsync("profile", body);

        // Kullanıcılar sayfasından değişirse yetkili e-postası da izler
        var me = (await r.Client.GetAsync($"users?search={second}"))["items"]![0]!;
        var third = NewMail();
        await r.Client.PutAsync($"users/{me["id"]}", new { fullName = "Test Kişi", email = third, roleId = me["roleId"]!.GetValue<Guid>(), isActive = true });
        await SignsInAsync(third, second);
        Assert.Equal(third, await ContactAsync());
    }

    [Fact]
    public async Task Yetkili_adi_ve_telefonu_kullanici_hesabiyla_birlikte_degisir()
    {
        var (admin, r) = (await rig.AdminAsync(), await rig.ResellerAsync());
        async Task<(string?, string?)> UserAsync()
        {
            var u = (await r.Client.GetAsync($"users?search={r.Email}"))["items"]![0]!;
            return (u["fullName"]!.GetValue<string>(), u["phone"]?.GetValue<string>());
        }
        async Task<(string?, string?)> ContactAsync()
        {
            var x = await admin.GetAsync($"resellers/{r.Id}");
            return (x["contactName"]!.GetValue<string>(), x["contactPhone"]!.GetValue<string>());
        }
        var body = Rig.ResellerBody();
        (body["contactEmail"], body["contactName"], body["contactPhone"]) = (r.Email, "Ayşe Yılmaz", "05321112233");
        var staff = await r.Client.UserAsync(await r.Client.RoleAsync("Personel", "users.view"));

        await admin.PutAsync($"resellers/{r.Id}", body);
        Assert.Equal(("Ayşe Yılmaz", "05321112233"), await UserAsync());
        Assert.Equal("Ayşe Yılmaz", (await r.Client.GetAsync("auth/me"))["fullName"]!.GetValue<string>());
        Assert.Equal("Test Kullanıcı", (await staff.Client.GetAsync("auth/me"))["fullName"]!.GetValue<string>());

        (body["contactName"], body["contactPhone"]) = ("Ayşe Demir", "05324445566");
        await r.Client.PutAsync("profile", body);
        Assert.Equal(("Ayşe Demir", "05324445566"), await UserAsync());

        // Kullanıcılar sayfasından değişince bayi bilgisi izler; telefon silinirse bayideki kalır
        var me = (await r.Client.GetAsync($"users?search={r.Email}"))["items"]![0]!;
        Task SaveAsync(string name, string? phone) => r.Client.PutAsync($"users/{me["id"]}", new { fullName = name, email = r.Email, phone, roleId = me["roleId"]!.GetValue<Guid>(), isActive = true });
        await SaveAsync("Ayşe Kaya", "05327778899");
        Assert.Equal(("Ayşe Kaya", "05327778899"), await ContactAsync());
        await SaveAsync("Ayşe Kaya", null);
        Assert.Equal(("Ayşe Kaya", "05327778899"), await ContactAsync());
    }

    [Fact]
    public async Task Bayi_sifresini_yalniz_yetkili_sistem_yoneticisi_sifirlar()
    {
        var (admin, a, b) = (await rig.AdminAsync(), await rig.ResellerAsync(), await rig.ResellerAsync());
        var path = $"resellers/{b.Id}/reset-password";
        await rig.Anonymous().FailsAsync(HttpStatusCode.Unauthorized, "POST", path);
        await a.Client.FailsAsync(HttpStatusCode.Forbidden, "POST", path);
        var editor = await admin.UserAsync(await admin.RoleAsync($"Düzenleyen {Guid.NewGuid():N}", "resellers.view", "resellers.update"));
        await editor.Client.FailsAsync(HttpStatusCode.Forbidden, "POST", path);
        await admin.FailsAsync(HttpStatusCode.NotFound, "POST", $"resellers/{Guid.NewGuid()}/reset-password");
        await b.Client.GetAsync("auth/me");
    }

    [Fact]
    public async Task Sifre_degisince_diger_oturumlar_kapanir()
    {
        var r = await rig.ResellerAsync();
        var second = await rig.Anonymous().LoginAsync(r.Email, Rig.Password);
        await second.ChangePasswordAsync(Rig.Password, "Baska-Sifre9");
        await second.GetAsync("auth/me");
        await r.Client.FailsAsync(HttpStatusCode.Unauthorized, "GET", "auth/me");
    }

    [Fact]
    public async Task Sifre_yenileme_baglantisi_tek_kullanimliktir()
    {
        var r = await rig.ResellerAsync();
        rig.Clock.Advance(TimeSpan.FromMinutes(3));
        await rig.Anonymous().PostAsync("auth/forgot-password", new { email = r.Email });
        await rig.Anonymous().PostAsync("auth/forgot-password", new { email = "olmayan@bayi.test" });
        Assert.DoesNotContain(rig.Email.Sent, x => x.To == "olmayan@bayi.test");
        var token = rig.Email.TokenFor(r.Email);
        await rig.Anonymous().PostAsync("auth/reset-password", new { token, newPassword = "Sifirlandi-1" });
        await r.Client.FailsAsync(HttpStatusCode.Unauthorized, "GET", "auth/me");
        await rig.Anonymous().LoginAsync(r.Email, "Sifirlandi-1");
        await rig.Anonymous().FailsAsync(HttpStatusCode.UnprocessableEntity, "POST", "auth/reset-password", new { token, newPassword = "Sifirlandi-2" });
    }

    [Fact]
    public async Task Bearer_anahtari_mobil_icin_calisir()
    {
        var c = rig.Anonymous();
        var login = await c.SendAsync("POST", "auth/login", Login(Rig.AdminEmail, Rig.Password));
        var cookie = login.Headers.GetValues("Set-Cookie").Single();
        Assert.Contains("httponly", cookie);
        Assert.Contains("samesite=strict", cookie);
        Assert.Contains("secure", cookie);
        var bare = rig.CreateClient(new() { HandleCookies = false });
        bare.DefaultRequestHeaders.Authorization = new("Bearer", cookie.Split('=')[1].Split(';')[0]);
        Assert.Equal(HttpStatusCode.OK, (await bare.GetAsync("/api/v1/auth/me")).StatusCode);
    }
}

public class UserAndRoleTests(Rig rig) : IClassFixture<Rig>
{
    [Fact]
    public async Task Yetki_degisikligi_aninda_gecerli_olur()
    {
        var r = await rig.ResellerAsync();
        var role = await r.Client.RoleAsync("Personel", Permissions.UsersView);
        var u = await r.Client.UserAsync(role);
        await u.Client.GetAsync("users");
        await u.Client.FailsAsync(HttpStatusCode.Forbidden, "GET", "roles");
        await r.Client.PutAsync($"roles/{role}", new { name = "Personel", permissions = new[] { Permissions.RolesView } });
        await u.Client.FailsAsync(HttpStatusCode.Forbidden, "GET", "users");
        await u.Client.GetAsync("roles");
        await r.Client.PutAsync($"users/{u.Id}", new { fullName = "Test Kullanıcı", email = u.Email, roleId = role, isActive = false });
        await u.Client.FailsAsync(HttpStatusCode.Unauthorized, "GET", "roles");
    }

    [Fact]
    public async Task Kimse_kendinden_yetkili_rolu_veremez_veya_yonetemez()
    {
        var r = await rig.ResellerAsync();
        var admins = (await r.Client.GetAsync("roles")).AsArray().Single(x => x!["isSystem"]!.GetValue<bool>())!["id"]!.GetValue<Guid>();
        var ownerId = (await r.Client.GetAsync("auth/me"))["id"]!.GetValue<Guid>();
        var hr = await r.Client.RoleAsync("İK", Permissions.UsersView, Permissions.UsersCreate, Permissions.UsersUpdate, Permissions.UsersDelete, Permissions.UsersSetPassword, Permissions.RolesView, Permissions.RolesCreate, Permissions.RolesUpdate);
        var u = await r.Client.UserAsync(hr);

        await u.Client.FailsAsync(HttpStatusCode.Forbidden, "POST", "users", new { fullName = "Yeni Kişi", email = "yeni1@bayi.test", roleId = admins });
        await u.Client.FailsAsync(HttpStatusCode.Forbidden, "PUT", $"users/{ownerId}/password", new { password = "Ele-Gecti1" });
        await u.Client.FailsAsync(HttpStatusCode.Forbidden, "DELETE", $"users/{ownerId}");
        await u.Client.FailsAsync(HttpStatusCode.Forbidden, "POST", "roles", new { name = "Süper", permissions = new[] { Permissions.ProfileUpdate } });
        await u.Client.FailsAsync(HttpStatusCode.Forbidden, "PUT", $"roles/{hr}", new { name = "İK", permissions = new[] { Permissions.RolesDelete } });
        await u.Client.FailsAsync(HttpStatusCode.UnprocessableEntity, "DELETE", $"users/{u.Id}");
        // Sistem yöneticisine özel yetki bayi rolüne eklenemez.
        await r.Client.FailsAsync(HttpStatusCode.BadRequest, "POST", "roles", new { name = "Kaçak", permissions = new[] { Permissions.ResellersView } });
        await r.Client.FailsAsync(HttpStatusCode.UnprocessableEntity, "DELETE", $"roles/{admins}");
        await r.Client.FailsAsync(HttpStatusCode.Conflict, "DELETE", $"roles/{hr}");
        await r.Client.DeleteAsync($"users/{u.Id}");
        await u.Client.FailsAsync(HttpStatusCode.Unauthorized, "GET", "auth/me");
        await r.Client.DeleteAsync($"roles/{hr}");
    }

    [Fact]
    public async Task Ayni_eposta_iki_kez_kullanilamaz_ama_silinen_kullanilabilir()
    {
        var a = await rig.ResellerAsync();
        var b = await rig.ResellerAsync();
        var role = await b.Client.RoleAsync("Personel", Permissions.UsersView);
        var body = new { fullName = "Kopya Kişi", email = a.Email.ToUpperInvariant(), roleId = role, isActive = true };
        var err = await b.Client.FailsAsync(HttpStatusCode.BadRequest, "POST", "users", body);
        Assert.NotNull(err["fields"]!["email"]);
        await (await rig.AdminAsync()).DeleteAsync($"resellers/{a.Id}");
        await b.Client.PostAsync("users", body);
    }

    [Fact]
    public async Task Turkce_harfle_arama_calisir()
    {
        var r = await rig.ResellerAsync();
        var role = await r.Client.RoleAsync("Personel");
        await r.Client.PostAsync("users", new { fullName = "Işıl ŞİŞLİGİL", email = "isil@bayi.test", roleId = role });
        foreach (var term in new[] { "şişli", "SISLI", "ışıl", "IŞIL" })
            Assert.Equal(1, (await r.Client.GetAsync($"users?search={Uri.EscapeDataString(term)}"))["total"]!.GetValue<int>());
    }
}

public class ResellerTests(Rig rig) : IClassFixture<Rig>
{
    [Fact]
    public async Task Gizli_bilgiler_sifreli_saklanir_ve_asla_donmez()
    {
        const string secret = "cok-gizli-smtp";
        object Smtp(string host, string? password) => new { host, port = 587, userName = "u", password, useSsl = true, fromAddress = "a@b.test" };
        var body = Rig.ResellerBody();
        body["smtp"] = System.Text.Json.JsonSerializer.SerializeToNode(Smtp("smtp.a.test", secret));
        var admin = await rig.AdminAsync();
        var id = (await admin.PostAsync("resellers", body))["id"]!.GetValue<Guid>();
        var dto = await admin.GetAsync($"resellers/{id}");
        Assert.True(dto["smtp"]!["hasPassword"]!.GetValue<bool>());
        Assert.DoesNotContain(secret, dto.ToJsonString());
        var cipher = await rig.DbAsync(s => s.UseAll(), async db => (await db.Resellers.FindAsync(id))!.Smtp.PasswordCipher!);
        Assert.DoesNotContain(secret, cipher);
        Assert.Equal(secret, new SecretBox(new string('t', 40)).Decrypt(cipher));

        body["smtp"] = System.Text.Json.JsonSerializer.SerializeToNode(Smtp("smtp.a.test", ""));
        await admin.PutAsync($"resellers/{id}", body);
        Assert.True((await admin.GetAsync($"resellers/{id}"))["smtp"]!["hasPassword"]!.GetValue<bool>());
        body["smtp"] = System.Text.Json.JsonSerializer.SerializeToNode(Smtp("saldirgan.test", ""));
        await admin.PutAsync($"resellers/{id}", body);
        Assert.False((await admin.GetAsync($"resellers/{id}"))["smtp"]!["hasPassword"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Bayi_kendi_bilgisini_degistirir_ama_adini_ve_durumunu_degistiremez()
    {
        var r = await rig.ResellerAsync("Değişmez Bayi");
        var body = Rig.ResellerBody("Başka Ad");
        body["isActive"] = false;
        body["address"] = "Yeni adres 5";
        await r.Client.PutAsync("profile", body);
        var p = await r.Client.GetAsync("profile");
        Assert.Equal("Değişmez Bayi", p["name"]!.GetValue<string>());
        Assert.True(p["isActive"]!.GetValue<bool>());
        Assert.Equal("Yeni adres 5", p["address"]!.GetValue<string>());
    }

    [Fact]
    public async Task Pasif_bayi_giremez()
    {
        var r = await rig.ResellerAsync("Pasif Bayi");
        var body = Rig.ResellerBody("Pasif Bayi");
        body["contactEmail"] = r.Email;
        body["isActive"] = false;
        await (await rig.AdminAsync()).PutAsync($"resellers/{r.Id}", body);
        await r.Client.FailsAsync(HttpStatusCode.Unauthorized, "GET", "users");
        await rig.Anonymous().FailsAsync(HttpStatusCode.Forbidden, "POST", "auth/login", new { email = r.Email, password = Rig.Password });
    }

    private static JsonObject SignUpBody(string? name = null)
    {
        var b = Rig.ResellerBody(name);
        foreach (var x in new[] { "type", "accountType", "isActive" }) b.Remove(x);
        b["password"] = Rig.Password;
        return b;
    }

    [Fact]
    public async Task Firma_hesabini_kendi_acar_onaylaninca_kendi_sifresiyle_girer()
    {
        var anon = rig.Anonymous();
        var err = await anon.FailsAsync(HttpStatusCode.BadRequest, "POST", "auth/sign-up", new { password = "kisa" });
        foreach (var f in new[] { "name", "address", "cityId", "districtId", "contactName", "contactPhone", "contactEmail", "password" }) Assert.NotNull(err["fields"]![f]);
        Assert.Equal(81, (await anon.GetAsync("cities")).AsArray().Count);

        var body = SignUpBody("Başvuran Firma");
        // Fazladan gönderilen alan onayı atlatamaz.
        (body["approvedAt"], body["isActive"], body["kind"]) = ("2020-01-01T00:00:00Z", true, "admin");
        await anon.PostAsync("auth/sign-up", body);
        var mail = body["contactEmail"]!.GetValue<string>();
        Assert.NotNull((await anon.FailsAsync(HttpStatusCode.BadRequest, "POST", "auth/sign-up", body))["fields"]!["contactEmail"]);
        Assert.Contains(rig.Email.Sent, x => x.To == Rig.AdminEmail && x.Text.Contains("Başvuran Firma"));

        // Onaydan önce giriş, şifre yenileme ve hesaba geçiş kapalıdır; yanlış şifreyle başvurunun durumu öğrenilemez.
        Assert.Equal("pending_approval", (await anon.FailsAsync(HttpStatusCode.Forbidden, "POST", "auth/login", new { email = mail, password = Rig.Password }))["code"]!.GetValue<string>());
        Assert.Equal("invalid_login", (await anon.FailsAsync(HttpStatusCode.Unauthorized, "POST", "auth/login", new { email = mail, password = "Yanlis-Sifre1" }))["code"]!.GetValue<string>());
        await anon.PostAsync("auth/forgot-password", new { email = mail });
        Assert.DoesNotContain(rig.Email.Sent, x => x.To == mail);
        var admin = await rig.AdminAsync();
        Assert.Equal(0, (await admin.GetAsync("resellers?search=basvuran"))["total"]!.GetValue<int>());
        var row = (await admin.GetAsync("resellers?pending=true&search=basvuran"))["items"]!.AsArray().Single()!;
        var id = row["id"]!.GetValue<Guid>();
        Assert.DoesNotContain(id.ToString(), (await admin.GetAsync("auth/resellers")).ToJsonString());
        await admin.FailsAsync(HttpStatusCode.NotFound, "POST", "auth/switch-reseller", new { resellerId = id });
        await (await rig.ResellerAsync()).Client.FailsAsync(HttpStatusCode.Forbidden, "POST", $"resellers/{id}/approve");

        await admin.PostAsync($"resellers/{id}/approve");
        await admin.FailsAsync(HttpStatusCode.Conflict, "POST", $"resellers/{id}/approve");
        Assert.Contains(rig.Email.Sent, x => x.To == mail && x.Subject == "Hesabınız onaylandı");
        var me = await (await anon.LoginAsync(mail, Rig.Password)).GetAsync("auth/me");
        Assert.Equal((false, "Başvuran Firma", id), (me["mustChangePassword"]!.GetValue<bool>(), me["resellerName"]!.GetValue<string>(), me["resellerId"]!.GetValue<Guid>()));
        Assert.Contains("users.create", me["permissions"]!.ToJsonString());
        Assert.DoesNotContain("resellers.", me["permissions"]!.ToJsonString());
    }

    [Fact]
    public async Task Basvuru_kayitli_firma_adini_aciga_vurmaz_onayda_denetlenir_ve_reddedilebilir()
    {
        await rig.ResellerAsync("Kayıtlı Firma");
        var body = SignUpBody("Kayıtlı Firma");
        await rig.Anonymous().PostAsync("auth/sign-up", body);
        var admin = await rig.AdminAsync();
        async Task<Guid> Pending() => (await admin.GetAsync("resellers?pending=true&search=kayitli"))["items"]!.AsArray().Single()!["id"]!.GetValue<Guid>();
        var id = await Pending();
        Assert.Equal("name_taken", (await admin.FailsAsync(HttpStatusCode.Conflict, "POST", $"resellers/{id}/approve"))["code"]!.GetValue<string>());
        await admin.DeleteAsync($"resellers/{id}");
        await rig.Anonymous().FailsAsync(HttpStatusCode.Unauthorized, "POST", "auth/login", new { email = body["contactEmail"]!.GetValue<string>(), password = Rig.Password });
        // Reddedilen firma aynı e-postayla yeniden başvurabilir.
        body["name"] = "Kayıtlı Firma 2";
        await rig.Anonymous().PostAsync("auth/sign-up", body);
        await admin.PostAsync($"resellers/{await Pending()}/approve");
        await rig.Anonymous().LoginAsync(body["contactEmail"]!.GetValue<string>(), Rig.Password);
    }

    [Fact]
    public async Task Logoyu_bayinin_her_kullanicisi_gorur_baska_bayi_goremez()
    {
        var r = await rig.ResellerAsync();
        async Task<string?> Version(Client c) => (await c.GetAsync("auth/me"))["logoVersion"]?.GetValue<string>();
        Assert.Null(await Version(r.Client));
        await r.Client.FailsAsync(HttpStatusCode.NotFound, "GET", "auth/logo");
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3];
        await r.Client.PutAsync("profile/logo", new ByteArrayContent(png));
        var user = (await r.Client.UserAsync(await r.Client.RoleAsync("Yetkisiz", Permissions.BuildingsView))).Client;
        Assert.NotNull(await Version(user));
        Assert.Equal(png, await (await user.SendAsync("GET", "auth/logo")).Content.ReadAsByteArrayAsync());
        await (await rig.ResellerAsync()).Client.FailsAsync(HttpStatusCode.NotFound, "GET", "auth/logo");
        var admin = await rig.AdminAsync();
        Assert.Null(await Version(admin));
        await admin.PostAsync("auth/switch-reseller", new { resellerId = r.Id });
        Assert.NotNull(await Version(admin));
    }

    [Fact]
    public async Task Gecersiz_bilgi_alan_alan_bildirilir_ve_dongu_engellenir()
    {
        var admin = await rig.AdminAsync();
        var body = Rig.ResellerBody();
        body["districtId"] = 1757; // Adana ilçesi, il 34
        body["contactEmail"] = "gecersiz";
        body["name"] = " ";
        var err = await admin.FailsAsync(HttpStatusCode.BadRequest, "POST", "resellers", body);
        foreach (var f in new[] { "districtId", "contactEmail", "name" }) Assert.NotNull(err["fields"]![f]);

        var a = await rig.ResellerAsync("Döngü A");
        await rig.ResellerAsync("Döngü B", x => x["parentId"] = a.Id);
        var b = (await admin.GetAsync("resellers?search=dongu b"))["items"]![0]!["id"]!.GetValue<Guid>();
        var update = Rig.ResellerBody("Döngü A");
        update["parentId"] = b;
        Assert.NotNull((await admin.FailsAsync(HttpStatusCode.BadRequest, "PUT", $"resellers/{a.Id}", update))["fields"]!["parentId"]);
        await admin.FailsAsync(HttpStatusCode.Conflict, "DELETE", $"resellers/{a.Id}");
    }

    [Fact]
    public async Task Logo_yalniz_gercek_gorsel_olabilir()
    {
        var r = await rig.ResellerAsync();
        await r.Client.FailsAsync(HttpStatusCode.UnprocessableEntity, "PUT", "profile/logo", new StringContent("<svg onload=alert(1)>"));
        await r.Client.PutAsync("profile/logo", new ByteArrayContent([0x89, 0x50, 0x4E, 0x47, 1, 2, 3]));
        var logo = await r.Client.SendAsync("GET", "profile/logo");
        Assert.Equal("image/png", logo.Content.Headers.ContentType!.MediaType);
        await r.Client.DeleteAsync("profile/logo");
        await r.Client.FailsAsync(HttpStatusCode.NotFound, "GET", "profile/logo");
    }
}
