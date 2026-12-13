using Microsoft.Data.Sqlite;

namespace Offside.Core.Library;

/// <summary>Atalhos para as consultas. Os valores vão sempre como parâmetros, nunca no texto.</summary>
internal static class Sql
{
    /// <summary>Abaixo do limite de 999 parâmetros por consulta das versões antigas do SQLite.</summary>
    public const int IdsPerQuery = 500;

    /// <summary>A ordem das categorias: a do utilizador primeiro, e as que ele não ordenou a seguir, pela do fornecedor.</summary>
    public const string CategoryOrderBy = "c.userPosition IS NULL, c.userPosition, c.position";

    public static SqliteCommand Command(
        this SqliteConnection connection,
        SqliteTransaction? transaction,
        string sql,
        params (string Name, object? Value)[] args)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Transaction = transaction;
        foreach (var (name, value) in args) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }

    public static int Execute(
        this SqliteConnection connection,
        SqliteTransaction? transaction,
        string sql,
        params (string Name, object? Value)[] args)
    {
        using var command = connection.Command(transaction, sql, args);
        return command.ExecuteNonQuery();
    }

    public static List<T> Query<T>(
        this SqliteConnection connection,
        SqliteTransaction? transaction,
        string sql,
        Func<SqliteDataReader, T> map,
        params (string Name, object? Value)[] args)
    {
        using var command = connection.Command(transaction, sql, args);
        using var reader = command.ExecuteReader();
        var rows = new List<T>();
        while (reader.Read()) rows.Add(map(reader));
        return rows;
    }

    /// <summary>A primeira coluna da primeira linha, ou nulo sem linhas ou com NULL.</summary>
    public static long? ScalarLong(
        this SqliteConnection connection,
        SqliteTransaction? transaction,
        string sql,
        params (string Name, object? Value)[] args)
    {
        using var command = connection.Command(transaction, sql, args);
        var value = command.ExecuteScalar();
        return value is null or DBNull ? null : Convert.ToInt64(value);
    }

    public static string? ScalarString(
        this SqliteConnection connection,
        SqliteTransaction? transaction,
        string sql,
        params (string Name, object? Value)[] args)
    {
        using var command = connection.Command(transaction, sql, args);
        var value = command.ExecuteScalar();
        return value is null or DBNull ? null : Convert.ToString(value);
    }

    public static int Count(
        this SqliteConnection connection,
        SqliteTransaction? transaction,
        string sql,
        params (string Name, object? Value)[] args) =>
        (int)(connection.ScalarLong(transaction, sql, args) ?? 0);

    /// <summary>Acrescenta um parâmetro por valor e devolve <c>($p0,$p1,…)</c> para um <c>IN</c>.</summary>
    public static string InList<T>(string prefix, IReadOnlyList<T> values, List<(string Name, object? Value)> args)
    {
        var names = new string[values.Count];
        for (var i = 0; i < values.Count; i++)
        {
            names[i] = "$" + prefix + i;
            args.Add((names[i], values[i]));
        }
        return "(" + string.Join(",", names) + ")";
    }

    /// <summary>Muda o valor de um parâmetro de um comando reutilizado em várias linhas.</summary>
    public static void Set(this SqliteCommand command, string name, object? value) =>
        command.Parameters[name].Value = value ?? DBNull.Value;

    /// <summary>Cria os parâmetros, ainda sem valor, de um comando reutilizado em várias linhas.</summary>
    public static void Declare(this SqliteCommand command, params string[] names)
    {
        foreach (var name in names) command.Parameters.AddWithValue(name, DBNull.Value);
    }

    public static int Bit(bool value) => value ? 1 : 0;

    public static bool Bool(this SqliteDataReader reader, int i) => reader.GetInt64(i) != 0;

    public static bool? BoolOrNull(this SqliteDataReader reader, int i) => reader.IsDBNull(i) ? null : reader.GetInt64(i) != 0;

    public static int? IntOrNull(this SqliteDataReader reader, int i) => reader.IsDBNull(i) ? null : reader.GetInt32(i);

    public static long? LongOrNull(this SqliteDataReader reader, int i) => reader.IsDBNull(i) ? null : reader.GetInt64(i);

    public static string? StringOrNull(this SqliteDataReader reader, int i) => reader.IsDBNull(i) ? null : reader.GetString(i);
}
