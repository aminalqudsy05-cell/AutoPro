using AutoPro.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace AutoPro.Infrastructure.Persistence;

public sealed class AutoProDbContextFactory : IDesignTimeDbContextFactory<AutoProDbContext>
{
    public AutoProDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__AutoPro")
            ?? "Server=(localdb)\\MSSQLLocalDB;Database=AutoPro;Trusted_Connection=True;TrustServerCertificate=True";

        var options = new DbContextOptionsBuilder<AutoProDbContext>()
            .UseSqlServer(connectionString)
            .Options;

        return new AutoProDbContext(options);
    }
}
