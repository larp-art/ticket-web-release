using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace LarpArt.Infrastructure.Data;

// Nur für Design-Time-Tools (dotnet ef migrations add/...). Program.cs validiert beim echten
// Start strenge Pflicht-Secrets (Jwt:Secret etc.) und lässt sich dafür nicht einfach per
// Umgebungsvariable/Kommandozeilen-Argument umgehen (dotnet ef reicht beides beim headless
// Hochfahren des Hosts nicht zuverlässig durch) — dieser Factory umgeht das vollständige
// Hosting und baut den DbContext direkt. Der Connection-String wird für "migrations add" nie
// tatsächlich zum Verbinden benutzt, nur für "database update" bräuchte er echte Zugangsdaten.
public class AppDbContextDesignTimeFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<AppDbContext>();
        optionsBuilder.UseNpgsql("Host=localhost;Port=5432;Database=larp_art_designtime;Username=larp_art;Password=designtime");
        return new AppDbContext(optionsBuilder.Options);
    }
}
