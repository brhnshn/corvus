using System.Data;
using Corvus.Api.Data;
using Microsoft.Data.Sqlite;

namespace Corvus.Api.Tests;

// Keep this test independent of CORVUS_DATA_DIR, including on developer machines.
internal sealed class TemporaryDatabase(string path) : IDbConnectionFactory
{
    public string DatabasePath { get; } = path;
    public string ConnectionString { get; } = new SqliteConnectionStringBuilder
    {
        DataSource = path,
        Pooling = false,
        ForeignKeys = true
    }.ToString();

    public IDbConnection CreateConnection()
    {
        var db = new SqliteConnection(ConnectionString);
        db.Open();
        return db;
    }
}
