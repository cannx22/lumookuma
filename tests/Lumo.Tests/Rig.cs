using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Lumo.Core.Common;
using Lumo.Core.Data;
using Lumo.Core.Email;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace Lumo.Tests;

/// <summary>Gerçek PostgreSQL üzerinde, test sınıfına özel geçici veritabanıyla çalışan uygulama.</summary>
public sealed class Rig : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string AdminEmail = "yonetici@test.local", AdminPassword = "Baslangic1", Password = "Yeni-Sifre1";
    private static readonly string DbServer = Environment.GetEnvironmentVariable("LUMO_TEST_DB") ?? "Host=127.0.0.1;Port=54329;Username=lumo";
    private readonly string _name = $"lumo_test_{Guid.NewGuid():N}";
    public string ConnectionString => $"{DbServer};Database={_name};Maximum Pool Size=20";
    public FakeEmail Email { get; } = new();
    public TestClock Clock { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder b)
    {
        b.UseEnvironment("Testing");
        b.UseSetting("DATABASE_URL", ConnectionString);
        b.UseSetting("PUBLIC_URL", "https://test.local");
        b.UseSetting("APP_SECRET", new string('t', 40));
        b.UseSetting("ADMIN_EMAIL", AdminEmail);
        b.UseSetting("ADMIN_PASSWORD", AdminPassword);
        b.UseSetting("AUTH_RATE_LIMIT", "10000");
        b.ConfigureServices(s =>
        {
            s.Replace(ServiceDescriptor.Singleton<IEmailSender>(Email));
            s.Replace(ServiceDescriptor.Singleton<TimeProvider>(Clock));
        });
    }

    async Task IAsyncLifetime.InitializeAsync()
    {
        await SqlAsync($"create database {_name}");
        _ = Services;
        var c = new Client(this);
        await c.LoginAsync(AdminEmail, AdminPassword);
        await c.ChangePasswordAsync(AdminPassword, Password);
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await SqlAsync($"drop database if exists {_name} with (force)");
    }

    private static async Task SqlAsync(string sql)
    {
        await using var c = new NpgsqlConnection($"{DbServer};Database=postgres;Pooling=false");
        await c.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, c);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<T> DbAsync<T>(Action<AccessScope> scope, Func<AppDb, Task<T>> action)
    {
        await using var s = Services.CreateAsyncScope();
        scope(s.ServiceProvider.GetRequiredService<AccessScope>());
        return await action(s.ServiceProvider.GetRequiredService<AppDb>());
    }

    public Client Anonymous() => new(this);
    public async Task<Client> AdminAsync() => await Anonymous().LoginAsync(AdminEmail, Password);

    /// <summary>Yeni bayi açar ve yöneticisiyle giriş yapmış istemci döner.</summary>
    public async Task<(Guid Id, string Email, Client Client)> ResellerAsync(string? name = null, Action<JsonObject>? change = null)
    {
        var body = ResellerBody(name);
        change?.Invoke(body);
        var created = await (await AdminAsync()).PostAsync("resellers", body);
        var mail = created["adminEmail"]!.GetValue<string>();
        var temp = created["temporaryPassword"]!.GetValue<string>();
        var client = await Anonymous().LoginAsync(mail, temp);
        await client.ChangePasswordAsync(temp, Password);
        return (created["id"]!.GetValue<Guid>(), mail, client);
    }

    public static JsonObject ResellerBody(string? name = null)
    {
        var tag = Guid.NewGuid().ToString("N")[..10];
        return new()
        {
            ["name"] = name ?? $"Bayi {tag}", ["type"] = "main", ["accountType"] = "limitedCompany", ["isActive"] = true, ["cityId"] = 34, ["districtId"] = 1421,
            ["address"] = "Deneme Mah. 1", ["contactName"] = "Test Kişi", ["contactEmail"] = $"{tag}@bayi.test", ["contactPhone"] = "05320000000"
        };
    }
}

public sealed class Client(Rig rig)
{
    public HttpClient Http { get; } = rig.CreateClient(new() { BaseAddress = new("https://localhost"), HandleCookies = true });

    public async Task<Client> LoginAsync(string email, string password)
    {
        await PostAsync("auth/login", new { email, password });
        return this;
    }

    public Task ChangePasswordAsync(string from, string to) => PostAsync("auth/change-password", new { currentPassword = from, newPassword = to });

    public async Task<HttpResponseMessage> SendAsync(string method, string path, object? body = null)
    {
        var m = new HttpRequestMessage(new(method), "/api/v1/" + path);
        m.Headers.Add("X-Lumo", "1");
        if (body is HttpContent c) m.Content = c;
        else if (body is not null) m.Content = JsonContent.Create(body);
        return await Http.SendAsync(m);
    }

    public Task<JsonNode> GetAsync(string path) => ReadAsync("GET", path, null);
    public Task<JsonNode> PostAsync(string path, object? body = null) => ReadAsync("POST", path, body);
    public Task<JsonNode> PutAsync(string path, object body) => ReadAsync("PUT", path, body);
    public Task DeleteAsync(string path) => ReadAsync("DELETE", path, null);

    private async Task<JsonNode> ReadAsync(string method, string path, object? body)
    {
        var r = await SendAsync(method, path, body);
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(r.IsSuccessStatusCode, $"{method} {path} -> {(int)r.StatusCode} {text}");
        return text.Length == 0 ? new JsonObject() : JsonNode.Parse(text)!;
    }

    public async Task<JsonNode> FailsAsync(HttpStatusCode status, string method, string path, object? body = null)
    {
        var r = await SendAsync(method, path, body);
        var text = await r.Content.ReadAsStringAsync();
        Assert.True(status == r.StatusCode, $"{method} {path}: beklenen {(int)status}, gelen {(int)r.StatusCode} {text}");
        return JsonNode.Parse(text)!;
    }

    public async Task<Guid> RoleAsync(string name, params string[] permissions) =>
        (await PostAsync("roles", new { name, permissions }))["id"]!.GetValue<Guid>();

    /// <summary>Verilen rolde kullanıcı açar, şifresini değiştirip giriş yapar.</summary>
    public async Task<(Guid Id, string Email, Client Client)> UserAsync(Guid roleId)
    {
        var mail = $"{Guid.NewGuid():N}@kullanici.test";
        var u = await PostAsync("users", new { fullName = "Test Kullanıcı", email = mail, roleId, isActive = true });
        var temp = u["temporaryPassword"]!.GetValue<string>();
        var c = await rig.Anonymous().LoginAsync(mail, temp);
        await c.ChangePasswordAsync(temp, Rig.Password);
        return (u["id"]!.GetValue<Guid>(), mail, c);
    }
}

public sealed class FakeEmail : IEmailSender
{
    public bool IsConfigured => true;
    public System.Collections.Concurrent.ConcurrentQueue<EmailMessage> Sent { get; } = new();
    public void Enqueue(EmailMessage message) => Sent.Enqueue(message);
    public string TokenFor(string mail) => Sent.Last(x => x.To == mail).Text.Split("/sifre-belirle#")[1][..64];
}

public sealed class TestClock : TimeProvider
{
    private TimeSpan _offset;
    public void Advance(TimeSpan t) => _offset += t;
    public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + _offset;
}
