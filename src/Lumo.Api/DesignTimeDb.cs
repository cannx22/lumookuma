using Lumo.Core.Common;
using Lumo.Core.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Lumo.Api;

/// <summary>"dotnet ef" komutları uygulamayı ve gizli ayarları çalıştırmadan modeli okuyabilsin diye.</summary>
public sealed class DesignTimeDb : IDesignTimeDbContextFactory<AppDb>
{
    public AppDb CreateDbContext(string[] args) => new(
        new DbContextOptionsBuilder<AppDb>().UseNpgsql("Host=127.0.0.1;Port=54329;Database=lumo_dev;Username=lumo").UseSnakeCaseNamingConvention().Options,
        new AccessScope(), TimeProvider.System);
}
