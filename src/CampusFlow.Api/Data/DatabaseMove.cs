using System.Data;
using CampusFlow.Api.Models;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Npgsql;

namespace CampusFlow.Api.Data;

/// <summary>
/// Moves the site to another PostgreSQL server. When PERMANENT_DATABASE_URL is set it is used instead of DATABASE_URL,
/// and the first start copies everything across. The old database is only read. The copy is one transaction:
/// if anything fails or a count differs, nothing is kept and the API does not start, so the host keeps the previous version running.
/// </summary>
public static class DatabaseMove
{
    private const string History = "__EFMigrationsHistory";

    public static async Task RunAsync(AppDbContext db, IConfiguration config, ILogger log)
    {
        if (config["PERMANENT_DATABASE_URL"] is not { Length: > 0 } || config["DATABASE_URL"] is not { Length: > 0 } old) return;
        if (await db.Users.AnyAsync()) return;

        await using var to = new NpgsqlConnection(DatabaseSetup.ToConnectionString(DatabaseSetup.Url(config)!));
        await to.OpenAsync();
        await using var target = await to.BeginTransactionAsync();
        // Two copies of the API can start together. The second waits here, then finds the work done.
        await ExecuteAsync(to, "SELECT pg_advisory_xact_lock(726001)");
        if (await CountAsync(to, "Users") > 0) return;

        await using var from = new NpgsqlConnection(DatabaseSetup.ToConnectionString(old));
        try { await from.OpenAsync(); }
        catch (NpgsqlException ex) { throw new InvalidOperationException("The old database in DATABASE_URL cannot be reached, so nothing was copied. To start with an empty database instead, remove DATABASE_URL.", ex); }
        // One fixed view of the old data, even if someone is still using the site.
        await using var source = await from.BeginTransactionAsync(IsolationLevel.RepeatableRead);
        await ExecuteAsync(from, "SET TRANSACTION READ ONLY");
        var version = $"SELECT string_agg(\"MigrationId\", ',' ORDER BY \"MigrationId\") FROM \"{History}\"";
        if (!Equals(await ScalarAsync(from, version), await ScalarAsync(to, version)))
            throw new InvalidOperationException("The old database is from another version of CampusFlow. Start this version once without PERMANENT_DATABASE_URL, then try again.");

        long rows = 0;
        foreach (var table in Tables(db.Model))
        {
            var columns = string.Join(", ", table.GetProperties().Select(p => $"\"{p.GetColumnName()}\""));
            var name = table.GetTableName()!;
            await using (var read = await from.BeginRawBinaryCopyAsync($"COPY \"{name}\" ({columns}) TO STDOUT (FORMAT BINARY)"))
            await using (var write = await to.BeginRawBinaryCopyAsync($"COPY \"{name}\" ({columns}) FROM STDIN (FORMAT BINARY)"))
                await read.CopyToAsync(write);
            var (before, after) = (await CountAsync(from, name), await CountAsync(to, name));
            if (before != after) throw new InvalidOperationException($"Copying {name} gave {after} rows instead of {before}, so nothing was kept.");
            rows += after;
            // New rows must continue after the copied ids.
            foreach (var p in table.GetProperties().Where(p => p.ValueGenerated == ValueGenerated.OnAdd && p.ClrType == typeof(int)))
            {
                var (t, c) = ($"\"{name}\"", $"\"{p.GetColumnName()}\"");
                await ExecuteAsync(to, $"SELECT setval(pg_get_serial_sequence('{t}', '{p.GetColumnName()}'), GREATEST((SELECT max({c}) FROM {t}), 1), EXISTS (SELECT 1 FROM {t})) WHERE pg_get_serial_sequence('{t}', '{p.GetColumnName()}') IS NOT NULL");
            }
        }
        var students = await CountAsync(to, "Students");
        await target.CommitAsync();

        db.Log(ActivityArea.Settings, "Database", $"Moved to the permanent database: {students} students, {rows} records in all, every count checked");
        await db.SaveChangesAsync();
        log.LogInformation("Moved to the permanent database: {Students} students, {Rows} records", students, rows);
    }

    /// <summary>Tables that others refer to come first.</summary>
    private static List<IEntityType> Tables(IModel model)
    {
        var (sorted, seen) = (new List<IEntityType>(), new HashSet<IEntityType>());
        void Visit(IEntityType t)
        {
            if (!seen.Add(t)) return;
            foreach (var key in t.GetForeignKeys()) Visit(key.PrincipalEntityType);
            sorted.Add(t);
        }
        foreach (var t in model.GetEntityTypes()) Visit(t);
        return sorted;
    }

    private static async Task<long> CountAsync(NpgsqlConnection c, string table) => (long)(await ScalarAsync(c, $"SELECT count(*) FROM \"{table}\""))!;
    private static async Task ExecuteAsync(NpgsqlConnection c, string sql) { await using var cmd = new NpgsqlCommand(sql, c); await cmd.ExecuteNonQueryAsync(); }
    private static async Task<object?> ScalarAsync(NpgsqlConnection c, string sql) { await using var cmd = new NpgsqlCommand(sql, c); return await cmd.ExecuteScalarAsync(); }
}
