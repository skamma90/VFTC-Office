using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using MongoDB.Driver;
using VftcDailyReport.Data;
using VftcDailyReport.MongoMigrator;

// Copies the old app's MongoDB data (users and the ten modules' records) into the new SQL Server database.
//
//   dotnet run --project tools/VftcDailyReport.MongoMigrator -- --Mongo "mongodb://root:pw@host:27017/?authSource=admin" --Sql "Server=…"
//
// Options (command line --Name value, or environment variable VFTC_Name):
//   Mongo          MongoDB connection string, or
//   Archive        a mongodump --archive file (.gz or not), read directly — no MongoDB server needed
//   MongoDatabase  database name; default: the one in the connection string, else "test" (Mongoose's default)
//   Sql            SQL Server connection string; default: the development LocalDB database
//   DryRun         true = read and check everything, write nothing
//
// Safe to run again: each copied row remembers its Mongo _id (LegacyId), so a second run adds only what is new.

var config = new ConfigurationBuilder()
    .AddEnvironmentVariables("VFTC_")
    .AddCommandLine(args)
    .Build();

var mongoUrl = config["Mongo"];
var archive = config["Archive"];
if (string.IsNullOrWhiteSpace(mongoUrl) == string.IsNullOrWhiteSpace(archive))
{
    Console.Error.WriteLine("""
        Give either a MongoDB connection string or a mongodump archive file.

        Usage:
          VftcDailyReport.MongoMigrator --Mongo "<mongodb connection string>" [--MongoDatabase test] [--Sql "<sql connection string>"] [--DryRun true]
          VftcDailyReport.MongoMigrator --Archive "<backup.gz>" [--MongoDatabase test] [--Sql "<sql connection string>"] [--DryRun true]
        """);
    return 2;
}

var sql = config["Sql"] ?? "Server=(localdb)\\MSSQLLocalDB;Database=VftcDailyReport;Trusted_Connection=True;TrustServerCertificate=True";
var dryRun = bool.TryParse(config["DryRun"], out var d) && d;

var shownSql = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(sql);
shownSql.Remove("Password");
Console.WriteLine($"SQL     : {shownSql.ConnectionString}");
Console.WriteLine(dryRun ? "Mode    : DRY RUN — nothing will be written" : "Mode    : copy");
Console.WriteLine();

var dbFactory = new SimpleDbContextFactory(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(sql).Options);

try
{
    IDocumentSource source;
    if (!string.IsNullOrWhiteSpace(archive))
    {
        source = new ArchiveSource(archive, config["MongoDatabase"]);
    }
    else
    {
        var url = MongoUrl.Create(mongoUrl);
        source = new MongoSource(new MongoClient(url).GetDatabase(config["MongoDatabase"] ?? url.DatabaseName ?? "test"));
    }
    var report = await new MongoImporter(source, dbFactory, dryRun, Console.Out).RunAsync();
    return report.Failed > 0 ? 1 : 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Stopped: {ex.Message}");
    return 1;
}

internal sealed class SimpleDbContextFactory(DbContextOptions<AppDbContext> options) : IDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext() => new(options);
}
