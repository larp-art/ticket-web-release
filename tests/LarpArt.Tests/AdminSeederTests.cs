using LarpArt.Api.Services;
using LarpArt.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LarpArt.Tests;

public class AdminSeederTests : IDisposable
{
    private readonly ServiceProvider _services;

    public AdminSeederTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        var dbName = Guid.NewGuid().ToString();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(dbName));
        services.AddIdentity<ApplicationUser, IdentityRole<Guid>>(o =>
            {
                // Wie Program.cs
                o.Password.RequiredLength = 10;
                o.Password.RequireNonAlphanumeric = false;
                o.Password.RequireUppercase = false;
                o.Password.RequireLowercase = false;
            })
            .AddEntityFrameworkStores<AppDbContext>()
            .AddDefaultTokenProviders();
        _services = services.BuildServiceProvider();
        Scoped<RoleManager<IdentityRole<Guid>>>().CreateAsync(new IdentityRole<Guid>(AdminSeeder.AdminRole)).GetAwaiter().GetResult();
    }

    public void Dispose() => _services.Dispose();

    private T Scoped<T>() where T : notnull => _services.CreateScope().ServiceProvider.GetRequiredService<T>();

    private static IConfiguration Config(string? email = null, string? password = null) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Seed:AdminEmail"] = email,
            ["Seed:AdminPassword"] = password,
        }).Build();

    private async Task SeedAsync(IConfiguration config, ILogger? logger = null) =>
        await AdminSeeder.SeedAsync(Scoped<UserManager<ApplicationUser>>(), config, logger ?? NullLogger.Instance);

    private async Task<IList<ApplicationUser>> AdminsAsync() =>
        await Scoped<UserManager<ApplicationUser>>().GetUsersInRoleAsync(AdminSeeder.AdminRole);

    [Fact]
    public async Task WithoutSeedConfig_CreatesDefaultAdminWithRandomPasswordAndLogsIt()
    {
        var logger = new CapturingLogger();

        await SeedAsync(Config(), logger);

        var admin = Assert.Single(await AdminsAsync());
        Assert.Equal(AdminSeeder.DefaultEmail, admin.Email);
        Assert.True(admin.MustChangePassword);
        var line = Assert.Single(logger.Lines, l => l.Contains("Startpasswort"));
        var password = line.Split("Startpasswort: ")[1].Split(' ')[0];
        Assert.Equal(20, password.Length);
        Assert.True(await Scoped<UserManager<ApplicationUser>>().CheckPasswordAsync(admin, password));
    }

    [Fact]
    public async Task WithSeedConfig_UsesConfiguredValuesAndDoesNotLogPassword()
    {
        var logger = new CapturingLogger();

        await SeedAsync(Config(" Chef@Example.org ", "eigenes-startpasswort-7"), logger);

        var admin = Assert.Single(await AdminsAsync());
        Assert.Equal("chef@example.org", admin.Email);
        Assert.True(await Scoped<UserManager<ApplicationUser>>().CheckPasswordAsync(admin, "eigenes-startpasswort-7"));
        Assert.DoesNotContain(logger.Lines, l => l.Contains("eigenes-startpasswort-7"));
    }

    [Fact]
    public async Task ExistingAdmin_NothingHappens()
    {
        await SeedAsync(Config("erster@example.org", "erstes-passwort-1"));

        await SeedAsync(Config("zweiter@example.org", "zweites-passwort-2"));

        Assert.Equal("erster@example.org", Assert.Single(await AdminsAsync()).Email);
    }

    [Fact]
    public async Task SeedAddressOwnedByNonAdmin_IsNotPromoted()
    {
        var users = Scoped<UserManager<ApplicationUser>>();
        Assert.True((await users.CreateAsync(new ApplicationUser { UserName = "admin@larp-art.eu", Email = "admin@larp-art.eu" }, "angreifer-passwort-1")).Succeeded);
        var logger = new CapturingLogger();

        await SeedAsync(Config(), logger);

        Assert.Empty(await AdminsAsync());
        Assert.Contains(logger.Lines, l => l.Contains("nicht automatisch hochgestuft"));
    }

    [Fact]
    public async Task TooShortConfiguredPassword_IsLoggedInsteadOfSilentlyIgnored()
    {
        var logger = new CapturingLogger();

        await SeedAsync(Config("chef@example.org", "kurz1"), logger);

        Assert.Empty(await AdminsAsync());
        Assert.Contains(logger.Lines, l => l.Contains("konnte nicht angelegt werden"));
    }

    [Fact]
    public void GeneratePassword_IsRandomAndAlwaysContainsDigitUpperAndLower()
    {
        Assert.NotEqual(AdminSeeder.GeneratePassword(), AdminSeeder.GeneratePassword());
        for (var i = 0; i < 500; i++)
        {
            var password = AdminSeeder.GeneratePassword();
            Assert.Contains(password, char.IsDigit);
            Assert.Contains(password, char.IsUpper);
            Assert.Contains(password, char.IsLower);
        }
    }

    private sealed class CapturingLogger : ILogger
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Lines.Add(formatter(state, exception));
    }
}
