using CareerPilot.Api.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CareerPilot.Evals;

/// <summary>
/// Banco isolado por teste (princípio do CaseFlow QA Lab: independência de
/// dados). SQLite em memória com as EF Migrations aplicadas — o mesmo
/// schema de produção, nunca EnsureCreated. Descartar o retorno fecha a
/// conexão e apaga o banco.
/// </summary>
public sealed class TestDb : IAsyncDisposable
{
    private readonly SqliteConnection _connection;

    public CareerPilotDbContext Db { get; }

    private TestDb(SqliteConnection connection, CareerPilotDbContext db)
    {
        _connection = connection;
        Db = db;
    }

    public static async Task<TestDb> CreateAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<CareerPilotDbContext>()
            .UseSqlite(connection)
            .Options;
        var db = new CareerPilotDbContext(options);
        await db.Database.MigrateAsync();
        return new TestDb(connection, db);
    }

    public async ValueTask DisposeAsync()
    {
        await Db.DisposeAsync();
        await _connection.DisposeAsync();
    }
}
