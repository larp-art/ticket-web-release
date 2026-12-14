using LarpArt.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LarpArt.Tests;

/// <summary>
/// Test gegen eine echte Postgres (Sperren, Transaktionen, Fremdschlüssel), die die InMemory-DB nicht kennt. Läuft nur, wenn
/// LARPART_TEST_POSTGRES die Verbindung zu einer Wegwerf-Instanz enthält, sonst übersprungen. Je Test eine eigene Datenbank.
/// </summary>
public sealed class PostgresFactAttribute : FactAttribute
{
    public const string Variable = "LARPART_TEST_POSTGRES";

    public PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable)))
            Skip = $"{Variable} ist nicht gesetzt (Verbindung zu einer Wegwerf-Postgres).";
    }
}

public sealed class PostgresTestDb : IAsyncDisposable
{
    readonly string connectionString =
        $"{Environment.GetEnvironmentVariable(PostgresFactAttribute.Variable)};Database=larpart_test_{Guid.NewGuid():N}";

    public AppDbContext Open() => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options);

    public static async Task<PostgresTestDb> CreateAsync()
    {
        var test = new PostgresTestDb();
        await using var db = test.Open();
        await db.Database.MigrateAsync();
        return test;
    }

    public async ValueTask DisposeAsync()
    {
        await using var db = Open();
        await db.Database.EnsureDeletedAsync();
    }
}
