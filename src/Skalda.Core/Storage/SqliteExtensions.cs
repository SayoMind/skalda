using Microsoft.Data.Sqlite;

namespace Skalda.Core.Storage;

/// <summary>Small helpers so repository code stays readable. Parameters are passed as (name, value) pairs.</summary>
internal static class SqliteExtensions
{
    public static SqliteCommand Command(this SqliteConnection c, string sql, params (string Name, object? Value)[] args)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args)
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return cmd;
    }

    public static int Exec(this SqliteConnection c, string sql, params (string Name, object? Value)[] args)
    {
        lock (c)
        {
            using var cmd = c.Command(sql, args);
            return cmd.ExecuteNonQuery();
        }
    }

    public static object? Scalar(this SqliteConnection c, string sql, params (string Name, object? Value)[] args)
    {
        lock (c)
        {
            using var cmd = c.Command(sql, args);
            var v = cmd.ExecuteScalar();
            return v is DBNull ? null : v;
        }
    }

    public static List<T> Query<T>(this SqliteConnection c, string sql, Func<SqliteDataReader, T> map, params (string Name, object? Value)[] args)
    {
        lock (c)
        {
            using var cmd = c.Command(sql, args);
            using var r = cmd.ExecuteReader();
            var list = new List<T>();
            while (r.Read()) list.Add(map(r));
            return list;
        }
    }

    public static string? StringOrNull(this SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
    public static long? Int64OrNull(this SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetInt64(i);
}
