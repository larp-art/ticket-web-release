using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LarpArt.Infrastructure.Data.TicketsBridge;

// Einmalige Umstellung einer Datenbank aus Larp-Art-Tickets (bis v2.1, eigene Migrationskette) auf die
// gemeinsame Kette von larp-art-web. Seit v2.2 haben tickets und web dieselben Migrationen; ältere
// tickets-Datenbanken tragen aber andere Migrationsnamen in __EFMigrationsHistory, obwohl ihr Schema
// gleich ist. Ohne diese Umstellung würde MigrateAsync vorhandene Tabellen noch einmal anlegen wollen.
//
// Ablauf, alles in einer Transaktion (bei jedem Fehler bleibt die Datenbank unverändert):
//  1. Nur wenn die Historie eine Migration enthält, die es nur in tickets gab — sonst sofort zurück.
//  2. tickets-Kette per idempotentem Skript zu Ende führen (tickets-migrations.sql, eingefroren aus
//     tickets 4192ba7): bringt jede veröffentlichte tickets-Version auf den letzten tickets-Stand.
//  3. Schema prüfen (tickets-schema.txt): alle Spalten der Kern-Tabellen müssen genau so vorhanden sein.
//  4. Historie umschreiben: tickets-Namen raus, web-Namen bis BridgePoint (+ AddDownloadFiles) rein.
// Danach wendet MigrateAsync nur noch die neueren web-Migrationen an.
//
// Geprüft am 2026-11-03: tickets 4192ba7 und web bis 20261031112025_PaymentDeadlineOptions ergeben
// dasselbe Schema und dieselben Startdaten, abgesehen von der Tabelle DownloadFiles (in web seit
// 20261103161535_AddDownloadFiles, mit identischer Definition).
public static class TicketsMigrationBridge
{
    // Letzte web-Migration, die dem letzten tickets-Stand entspricht
    private const string BridgePoint = "20261031112025_PaymentDeadlineOptions";
    // Gab es in tickets schon (20261021132516_AddDownloadFiles), in web erst später
    private const string WebDownloadFiles = "20261103161535_AddDownloadFiles";
    private const string TicketsLast = "20261031112021_PaymentDeadlineOptions";

    // Migrationen, die es nur in der alten tickets-Kette gab
    private static readonly string[] TicketsOnly =
    [
        "20260916094301_EmailSmtpSettings", "20260920162238_AddEventPaymentRecipient",
        "20260920170703_AddModuleEditPermissions", "20260920190708_AddTicketverwaltungRole",
        "20261021130341_AddEventDiscount", "20261021132516_AddDownloadFiles",
        "20261021132819_AddEventPaymentDueDate", "20261021134705_AddOrgaArea",
        "20261021145033_AddOrgaFinance", "20261022104554_AddOrgaDiagram", "20261022105111_AddOrgaRoles",
        "20261029121329_CheckInTicketCode", "20261029122009_CheckInPermissions", "20261029122412_CheckInSync",
        "20261030120604_DoorPaymentExtras", "20261030120818_InfomailPermission", "20261030121610_CheckOut",
        "20261030155209_CheckInHardening", "20261030162904_AccessCodePermission",
        "20261030165328_DashboardPermission", "20261031104729_AddEventLastPaymentDate",
        TicketsLast,
    ];

    public static async Task RunAsync(AppDbContext db, ILogger logger, CancellationToken ct = default)
    {
        var conn = db.Database.GetDbConnection();
        var wasClosed = conn.State != ConnectionState.Open;
        if (wasClosed) await conn.OpenAsync(ct);
        try
        {
            var applied = await ReadHistoryAsync(conn, null, ct);
            if (applied == null || !applied.Overlaps(TicketsOnly)) return;

            logger.LogWarning("Datenbank stammt aus Larp-Art-Tickets (eigene Migrationskette) — stelle einmalig auf die gemeinsame Kette um.");
            await using var tx = await conn.BeginTransactionAsync(ct);

            // 2. tickets-Kette zu Ende führen
            await ExecAsync(conn, tx, await ReadResourceAsync("tickets-migrations.sql"), ct);
            applied = (await ReadHistoryAsync(conn, tx, ct))!;
            if (!applied.Contains(TicketsLast))
                throw new InvalidOperationException("Umstellung abgebrochen: Die tickets-Migrationen ließen sich nicht abschließen.");

            // 3. Schema prüfen
            var problems = await CheckSchemaAsync(conn, tx, ct);
            if (problems.Count > 0)
                throw new InvalidOperationException(
                    "Umstellung abgebrochen, nichts geändert: Das Schema weicht vom erwarteten tickets-Stand ab ("
                    + string.Join("; ", problems.Take(10)) + (problems.Count > 10 ? $"; … {problems.Count - 10} weitere" : "") + ").");

            // 4. Historie umschreiben
            var productVersion = await ScalarAsync(conn, tx,
                "SELECT \"ProductVersion\" FROM \"__EFMigrationsHistory\" ORDER BY \"MigrationId\" DESC LIMIT 1", ct) ?? "9.0.0";
            var webIds = db.Database.GetMigrations()
                .Where(id => string.CompareOrdinal(id, BridgePoint) <= 0)
                .Append(WebDownloadFiles)
                .ToList();
            if (!webIds.Contains(BridgePoint) || !db.Database.GetMigrations().Contains(WebDownloadFiles))
                throw new InvalidOperationException("Umstellung abgebrochen: Die erwarteten web-Migrationen fehlen in diesem Build.");

            await using (var del = Command(conn, tx, "DELETE FROM \"__EFMigrationsHistory\" WHERE \"MigrationId\" = ANY(@ids)"))
            {
                AddParam(del, "ids", TicketsOnly);
                await del.ExecuteNonQueryAsync(ct);
            }
            await using (var ins = Command(conn, tx,
                "INSERT INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") " +
                "SELECT unnest(@ids), @pv ON CONFLICT (\"MigrationId\") DO NOTHING"))
            {
                AddParam(ins, "ids", webIds.ToArray());
                AddParam(ins, "pv", productVersion);
                await ins.ExecuteNonQueryAsync(ct);
            }

            // Gegenprobe: bis zum BridgePoint genau die web-Kette, keine tickets-Namen mehr
            applied = (await ReadHistoryAsync(conn, tx, ct))!;
            var missing = webIds.Where(id => !applied.Contains(id)).ToList();
            var foreign = applied.Where(id => string.CompareOrdinal(id, BridgePoint) <= 0 && !webIds.Contains(id)).ToList();
            if (missing.Count > 0 || foreign.Count > 0)
                throw new InvalidOperationException(
                    $"Umstellung abgebrochen: Historie passt nicht (fehlend: {string.Join(", ", missing)}; fremd: {string.Join(", ", foreign)}).");

            await tx.CommitAsync(ct);
            logger.LogWarning("Umstellung auf die gemeinsame Migrationskette abgeschlossen ({Count} Einträge).", webIds.Count);
        }
        finally
        {
            if (wasClosed) await conn.CloseAsync();
        }
    }

    // null, wenn es noch keine Historie gibt (frische Datenbank)
    private static async Task<HashSet<string>?> ReadHistoryAsync(DbConnection conn, DbTransaction? tx, CancellationToken ct)
    {
        if (await ScalarAsync(conn, tx, "SELECT to_regclass('public.\"__EFMigrationsHistory\"')::text", ct) == null)
            return null;
        var ids = new HashSet<string>();
        await using var cmd = Command(conn, tx, "SELECT \"MigrationId\" FROM \"__EFMigrationsHistory\"");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) ids.Add(r.GetString(0));
        return ids;
    }

    private static async Task<List<string>> CheckSchemaAsync(DbConnection conn, DbTransaction tx, CancellationToken ct)
    {
        var expected = (await ReadResourceAsync("tickets-schema.txt"))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet();
        var tables = expected.Select(l => l.Split('|')[0]).ToHashSet();

        var actual = new HashSet<string>();
        await using (var cmd = Command(conn, tx,
            "SELECT table_name || '|' || column_name || '|' || data_type || '|' || is_nullable " +
            "FROM information_schema.columns WHERE table_schema = 'public' AND table_name = ANY(@t)"))
        {
            AddParam(cmd, "t", tables.ToArray());
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) actual.Add(r.GetString(0));
        }
        return expected.Except(actual).Select(l => "fehlt " + l)
            .Concat(actual.Except(expected).Select(l => "zusätzlich " + l))
            .ToList();
    }

    private static async Task<string> ReadResourceAsync(string name)
    {
        var asm = typeof(TicketsMigrationBridge).Assembly;
        var full = asm.GetManifestResourceNames().Single(n => n.EndsWith("." + name, StringComparison.Ordinal));
        await using var s = asm.GetManifestResourceStream(full)!;
        using var reader = new StreamReader(s);
        return await reader.ReadToEndAsync();
    }

    private static DbCommand Command(DbConnection conn, DbTransaction? tx, string sql)
    {
        var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.CommandTimeout = 600;
        return cmd;
    }

    private static void AddParam(DbCommand cmd, string name, object value)
    {
        var p = cmd.CreateParameter();
        p.ParameterName = name;
        p.Value = value;
        cmd.Parameters.Add(p);
    }

    private static async Task ExecAsync(DbConnection conn, DbTransaction tx, string sql, CancellationToken ct)
    {
        await using var cmd = Command(conn, tx, sql);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<string?> ScalarAsync(DbConnection conn, DbTransaction? tx, string sql, CancellationToken ct)
    {
        await using var cmd = Command(conn, tx, sql);
        return await cmd.ExecuteScalarAsync(ct) as string;
    }
}
