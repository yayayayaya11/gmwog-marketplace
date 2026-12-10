using Microsoft.Data.SqlClient;

namespace Gmwog.Data;

public sealed class MarketDatabase(string connectionString)
{
    public SqlConnection Open()
    {
        var connection = new SqlConnection(connectionString);
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    public void Initialize()
    {
        var options = new SqlConnectionStringBuilder(connectionString);
        var databaseName = options.InitialCatalog;
        if (databaseName.Length == 0)
            throw new InvalidOperationException("Укажите имя базы GMWOG в строке подключения.");

        options.InitialCatalog = "master";
        using (var master = new SqlConnection(options.ConnectionString))
        {
            master.Open();
            master.Execute("""
                DECLARE @lockResult int;
                EXEC @lockResult = sys.sp_getapplock @Resource = @lock, @LockMode = N'Exclusive',
                    @LockOwner = N'Session', @LockTimeout = 15000;
                IF @lockResult < 0 THROW 51000, 'Could not lock GMWOG database creation.', 1;
                BEGIN TRY
                    IF DB_ID(@database) IS NULL
                    BEGIN
                        DECLARE @sql nvarchar(300) = N'CREATE DATABASE ' + QUOTENAME(@database);
                        EXEC sys.sp_executesql @sql;
                    END;
                END TRY
                BEGIN CATCH
                    EXEC sys.sp_releaseapplock @Resource = @lock, @LockOwner = N'Session';
                    THROW;
                END CATCH;
                EXEC sys.sp_releaseapplock @Resource = @lock, @LockOwner = N'Session';
                """, null, ("@database", databaseName), ("@lock", $"GMWOG.Database.{databaseName}"));
        }

        using var connection = Open();
        using var resource = typeof(MarketDatabase).Assembly.GetManifestResourceStream("Gmwog.Data.Setup.sql")!;
        using var reader = new StreamReader(resource);
        const string schemaStart = "-- GMWOG schema";
        var script = reader.ReadToEnd();
        connection.Execute(script[script.IndexOf(schemaStart, StringComparison.Ordinal)..]);
    }
}

public static class SqlQueries
{
    public static SqlTransaction BeginWrite(this SqlConnection connection)
    {
        var transaction = connection.BeginTransaction();
        try
        {
            connection.Execute("""
                DECLARE @result int;
                EXEC @result = sys.sp_getapplock @Resource = N'GMWOG.Write', @LockMode = N'Exclusive',
                    @LockOwner = N'Transaction', @LockTimeout = 10000;
                IF @result < 0 THROW 51001, 'Could not acquire the marketplace write lock.', 1;
                """, transaction);
            return transaction;
        }
        catch
        {
            transaction.Dispose();
            throw;
        }
    }

    private static SqlCommand Create(
        SqlConnection connection, string sql, SqlTransaction? transaction,
        (string Name, object? Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Transaction = transaction;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }

    public static int Execute(
        this SqlConnection connection, string sql, SqlTransaction? transaction = null,
        params (string Name, object? Value)[] parameters)
    {
        using var command = Create(connection, sql, transaction, parameters);
        return command.ExecuteNonQuery();
    }

    public static object? Scalar(
        this SqlConnection connection, string sql, SqlTransaction? transaction = null,
        params (string Name, object? Value)[] parameters)
    {
        using var command = Create(connection, sql, transaction, parameters);
        var value = command.ExecuteScalar();
        return value is DBNull ? null : value;
    }

    public static List<T> Query<T>(
        this SqlConnection connection, string sql, Func<SqlDataReader, T> map,
        SqlTransaction? transaction = null, params (string Name, object? Value)[] parameters)
    {
        using var command = Create(connection, sql, transaction, parameters);
        using var reader = command.ExecuteReader();
        var rows = new List<T>();
        while (reader.Read())
            rows.Add(map(reader));
        return rows;
    }
}
