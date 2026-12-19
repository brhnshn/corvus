using System.Text.Json;
using Corvus.Api.Models;

namespace Corvus.Api.Data;

internal static class SqliteRows
{
    // Buffered Dapper.AOT queries already return a List. Avoid a copy and the
    // runtime SqlMapper.AsList dependency in the native executable.
    internal static List<T> BufferedList<T>(this IEnumerable<T> rows) => rows as List<T> ?? rows.ToList();

    // One bound scalar for SQLite json_each, independent of the inventory size.
    // Passing IEnumerable as an IN parameter generates SqlMapper.PackListParameters.
    internal static string Ids(List<string> ids) =>
        JsonSerializer.Serialize(ids, CorvusJsonSerializerContext.Default.ListString);
}
