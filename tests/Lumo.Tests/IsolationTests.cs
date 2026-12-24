using System.Net;
using Lumo.Api.Auth;
using Lumo.Core.Common;
using Lumo.Core.Identity;
using Lumo.Core.Resellers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Lumo.Tests;

public class IsolationTests(Rig rig) : IClassFixture<Rig>
{
    [Fact]
    public async Task Bayi_baska_bayinin_kullanici_ve_rollerine_erisemez()
    {
        var a = await rig.ResellerAsync();
        var b = await rig.ResellerAsync();
        var roleB = await b.Client.RoleAsync("Okuyucu", Permissions.UsersView);
        var userB = await b.Client.UserAsync(roleB);

        var users = await a.Client.GetAsync("users");
        Assert.Equal(1, users["total"]!.GetValue<int>());
        Assert.Equal(a.Email, users["items"]![0]!["email"]!.GetValue<string>());
        Assert.DoesNotContain(roleB.ToString(), (await a.Client.GetAsync("roles")).ToJsonString());

        var body = new { fullName = "Ele Geçirildi", email = "x@y.test", roleId = roleB, isActive = true };
        await a.Client.FailsAsync(HttpStatusCode.NotFound, "PUT", $"users/{userB.Id}", body);
        await a.Client.FailsAsync(HttpStatusCode.NotFound, "PUT", $"users/{userB.Id}/password", new { password = "Baska-Sifre1" });
        await a.Client.FailsAsync(HttpStatusCode.NotFound, "DELETE", $"users/{userB.Id}");
        await a.Client.FailsAsync(HttpStatusCode.NotFound, "PUT", $"roles/{roleB}", new { name = "Yeni", permissions = Array.Empty<string>() });
        await a.Client.FailsAsync(HttpStatusCode.NotFound, "DELETE", $"roles/{roleB}");
        // Başka bayinin rolü kendi kullanıcısına da verilemez.
        await a.Client.FailsAsync(HttpStatusCode.BadRequest, "POST", "users", body);
        await userB.Client.GetAsync("users");
    }

    [Fact]
    public async Task Ust_bayi_alt_bayinin_verisini_goremez_ve_bayi_uclari_kapalidir()
    {
        var parent = await rig.ResellerAsync();
        var child = await rig.ResellerAsync(change: x => { x["parentId"] = parent.Id; x["type"] = "sub"; });
        await parent.Client.FailsAsync(HttpStatusCode.Forbidden, "GET", "resellers");
        await parent.Client.FailsAsync(HttpStatusCode.Forbidden, "GET", $"resellers/{child.Id}");
        await parent.Client.FailsAsync(HttpStatusCode.Forbidden, "DELETE", $"resellers/{child.Id}");
        await parent.Client.FailsAsync(HttpStatusCode.Forbidden, "POST", "auth/switch-reseller", new { resellerId = child.Id });
        Assert.Equal(1, (await parent.Client.GetAsync("users"))["total"]!.GetValue<int>());
        Assert.Equal(parent.Id, (await parent.Client.GetAsync("profile"))["id"]!.GetValue<Guid>());
    }

    [Fact]
    public async Task Silinen_bayinin_kullanicisi_giremez_ve_asla_yonetici_olmaz()
    {
        var r = await rig.ResellerAsync();
        await (await rig.AdminAsync()).DeleteAsync($"resellers/{r.Id}");
        await r.Client.FailsAsync(HttpStatusCode.Unauthorized, "GET", "auth/me");
        await rig.Anonymous().FailsAsync(HttpStatusCode.Unauthorized, "POST", "auth/login", new { email = r.Email, password = Rig.Password });

        // Veri bozulsa ve yalnızca bayi silinmiş görünse bile kullanıcı içeri alınmaz.
        var r2 = await rig.ResellerAsync();
        await rig.DbAsync(s => s.UseAll(), db => db.Resellers.Where(x => x.Id == r2.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.DeletedAt, DateTime.UtcNow)));
        await r2.Client.FailsAsync(HttpStatusCode.Unauthorized, "GET", "auth/me");
        await rig.Anonymous().FailsAsync(HttpStatusCode.Forbidden, "POST", "auth/login", new { email = r2.Email, password = Rig.Password });

        // Veritabanı kuralı: bayisiz bayi kullanıcısı kaydedilemez.
        await Assert.ThrowsAsync<PostgresException>(() => rig.DbAsync(s => s.UseAll(),
            db => db.Database.ExecuteSqlAsync($"update users set reseller_id = null where email = {r2.Email}")));
    }

    [Fact]
    public async Task Kapsam_belirlenmemisse_hicbir_sey_gorunmez_ve_yazilamaz()
    {
        var r = await rig.ResellerAsync();
        Assert.Equal(0, await rig.DbAsync(_ => { }, db => db.Users.CountAsync()));
        Assert.Equal(0, await rig.DbAsync(_ => { }, db => db.Roles.CountAsync()));
        Assert.Equal(0, await rig.DbAsync(_ => { }, db => db.Resellers.CountAsync()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => rig.DbAsync(_ => { }, db =>
        {
            db.Roles.Add(new Role { ResellerId = r.Id, Name = "Sızma" });
            return db.SaveChangesAsync();
        }));
        var other = await rig.ResellerAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => rig.DbAsync(s => s.UseReseller(other.Id), async db =>
        {
            var role = await db.Roles.IgnoreQueryFilters().FirstAsync(x => x.ResellerId == r.Id);
            role.Name = "Ele geçirildi";
            return await db.SaveChangesAsync();
        }));
    }

    [Fact]
    public async Task Yonetici_bayiye_gecince_yalniz_o_bayiyi_gorur()
    {
        var a = await rig.ResellerAsync();
        var admin = await rig.AdminAsync();
        await admin.PostAsync("auth/switch-reseller", new { resellerId = a.Id });
        var me = await admin.GetAsync("auth/me");
        Assert.True(me["isActing"]!.GetValue<bool>());
        Assert.Equal(a.Email, (await admin.GetAsync("users"))["items"]![0]!["email"]!.GetValue<string>());
        await admin.FailsAsync(HttpStatusCode.Forbidden, "GET", "resellers");
        await admin.DeleteAsync("auth/switch-reseller");
        Assert.True((await admin.GetAsync("resellers"))["total"]!.GetValue<int>() >= 1);
        Assert.Equal(1, await rig.DbAsync(s => s.UseAll(), db => db.AuditLogs.CountAsync(x => x.Action == "reseller.switch" && x.TargetId == a.Id)));
    }

    [Fact]
    public async Task Yonetici_bir_bayiden_digerine_dogrudan_gecer_ve_adlar_bayiler_arasinda_sizmaz()
    {
        var (a, b) = (await rig.ResellerAsync(), await rig.ResellerAsync());
        var admin = await rig.AdminAsync();
        await admin.PostAsync("auth/switch-reseller", new { resellerId = a.Id });
        Assert.Contains(b.Id.ToString(), (await admin.GetAsync("auth/resellers")).ToJsonString());
        await admin.PostAsync("auth/switch-reseller", new { resellerId = b.Id });
        Assert.Equal(b.Email, (await admin.GetAsync("users"))["items"]![0]!["email"]!.GetValue<string>());

        // Geçiş kaydı gidilen bayiye yazılır; önceki bayinin kayıtlarında diğerinin izi olmaz.
        Assert.DoesNotContain(b.Id.ToString(), (await a.Client.GetAsync("audit")).ToJsonString());
        Assert.Equal(b.Id, await rig.DbAsync(s => s.UseAll(), db => db.AuditLogs.Where(x => x.Action == "reseller.switch" && x.TargetId == b.Id).Select(x => x.ResellerId).SingleAsync()));

        await a.Client.FailsAsync(HttpStatusCode.Forbidden, "GET", "auth/resellers");
        Assert.False((await a.Client.GetAsync("auth/me"))["canSwitch"]!.GetValue<bool>());
    }

    [Fact]
    public void Her_uc_noktanin_erisim_kurali_vardir()
    {
        var missing = rig.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is null && e.Metadata.GetMetadata<AccessRule>() is null).Select(e => e.DisplayName);
        Assert.Empty(missing);
        string[] open = ["/health", "/api/v1/auth/login", "/api/v1/auth/forgot-password", "/api/v1/auth/reset-password", "/api/v1/auth/sign-up", "/api/v1/cities", "/api/{**rest}", "{*path:nonfile}"];
        var anonymous = rig.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is not null).Select(e => e.RoutePattern.RawText!);
        Assert.Equal(open.Order(), anonymous.Order());
    }

    [Fact]
    public void Bayiye_ait_her_tablo_otomatik_filtrelidir()
    {
        using var s = rig.Services.CreateScope();
        var types = s.ServiceProvider.GetRequiredService<Lumo.Core.Data.AppDb>().Model.GetEntityTypes()
            .Where(t => !t.IsOwned() && t.FindProperty("ResellerId") is not null).ToList();
        Assert.NotEmpty(types);
        Assert.All(types, t => Assert.NotEmpty(t.GetDeclaredQueryFilters()));
    }
}
