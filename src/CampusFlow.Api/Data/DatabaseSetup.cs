using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CampusFlow.Api.Data;

public static class DatabaseSetup
{
    /// <summary>
    /// Uses PostgreSQL when DATABASE_URL is set (Render, Neon, Supabase and others provide one).
    /// Otherwise uses a local SQLite file so the project runs with nothing to install.
    /// </summary>
    public static void AddDatabase(this IServiceCollection services, IConfiguration config)
    {
        var url = config["DATABASE_URL"];
        services.AddDbContext<AppDbContext>(options =>
        {
            if (!string.IsNullOrWhiteSpace(url))
                options.UseNpgsql(ToConnectionString(url));
            else
                options.UseSqlite($"Data Source={config["SQLITE_PATH"] ?? "campusflow.db"}");
        });
    }

    public static string ToConnectionString(string url)
    {
        if (!url.StartsWith("postgres://") && !url.StartsWith("postgresql://")) return url;
        var uri = new Uri(url);
        var user = uri.UserInfo.Split(':', 2);
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port > 0 ? uri.Port : 5432,
            Database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')),
            Username = Uri.UnescapeDataString(user[0]),
            Password = user.Length > 1 ? Uri.UnescapeDataString(user[1]) : null,
            SslMode = uri.Query.Contains("sslmode=require") ? SslMode.Require : SslMode.Prefer,
            MaxPoolSize = 20
        };
        return builder.ConnectionString;
    }

    public static async Task PrepareAsync(AppDbContext db)
    {
        if (db.Database.IsNpgsql()) await db.Database.MigrateAsync();
        else if (!await db.Database.EnsureCreatedAsync()) await AddMissingTablesAsync(db);
    }

    /// <summary>
    /// Migrations target PostgreSQL, so a local SQLite file made by an older version gets its new tables here.
    /// Changed columns are not handled: delete the file to start again.
    /// </summary>
    private static async Task AddMissingTablesAsync(AppDbContext db)
    {
        var script = db.Database.GenerateCreateScript()
            .Replace("CREATE TABLE ", "CREATE TABLE IF NOT EXISTS ")
            .Replace("CREATE INDEX ", "CREATE INDEX IF NOT EXISTS ")
            .Replace("CREATE UNIQUE INDEX ", "CREATE UNIQUE INDEX IF NOT EXISTS ");
        await db.Database.ExecuteSqlRawAsync(script.Replace("{", "{{").Replace("}", "}}"));
    }
}
