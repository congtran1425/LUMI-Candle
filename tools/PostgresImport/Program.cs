using System.Data;
using System.Text.RegularExpressions;
using LUMI_Candle.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

return await RunAsync();

static async Task<int> RunAsync()
{
    var name = Environment.GetEnvironmentVariable("LUMI_POSTGRES_IMPORT_DATABASE");
    if (name is null || !Regex.IsMatch(name, @"\Alumi_import_[a-z0-9_]{1,40}\z", RegexOptions.CultureInvariant))
    {
        Console.Error.WriteLine("Set LUMI_POSTGRES_IMPORT_DATABASE to a new lumi_import_* database name.");
        return 2;
    }

    try
    {
        var sqlSource = Require("LUMI_SQLSERVER_SOURCE");
        var pg = new NpgsqlConnectionStringBuilder(Require("LUMI_POSTGRES_ADMIN"));
        await using var source = new SqlConnection(sqlSource);
        await source.OpenAsync();
        await using var sourceTransaction = (SqlTransaction)await source.BeginTransactionAsync(IsolationLevel.Serializable);
        await RequireSourceVersionAsync(source, sourceTransaction);

        await using (var admin = new NpgsqlConnection(pg.ConnectionString))
        {
            await admin.OpenAsync();
            // CREATE DATABASE refuses an existing name. Never overwrite or drop an existing database.
            await using var create = new NpgsqlCommand($"CREATE DATABASE {Quote(name)} ENCODING 'UTF8' TEMPLATE template0", admin);
            await create.ExecuteNonQueryAsync();
        }
        pg.Database = name;
        var options = new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql(pg.ConnectionString).Options;
        await using (var db = new ApplicationDbContext(options))
            await db.Database.MigrateAsync();

        await using var target = new NpgsqlConnection(pg.ConnectionString);
        await target.OpenAsync();
        await using var transaction = await target.BeginTransactionAsync();
        var tables = await ReadTargetTablesAsync(target, transaction);
        await CheckSourceTablesAsync(source, sourceTransaction, tables);
        var executionOrder = await OrderByDependenciesAsync(target, transaction, tables);
        await using (var emptySeeds = new NpgsqlCommand(
            "TRUNCATE TABLE " + string.Join(", ", tables.Keys.Select(Qualified)), target, transaction))
            await emptySeeds.ExecuteNonQueryAsync();

        var total = 0L;
        foreach (var table in executionOrder)
        {
            var count = await ImportTableAsync(source, sourceTransaction, target, transaction, table, tables[table]);
            total += count;
            Console.WriteLine($"{table}: {count} rows verified");
        }
        await CheckTotalsAsync(source, sourceTransaction, target, transaction);
        await transaction.CommitAsync();
        await sourceTransaction.CommitAsync();
        Console.WriteLine($"Imported {tables.Count} tables and {total} rows.");
        return 0;
    }
    catch (PostgresException exception)
    {
        Console.Error.WriteLine($"Import stopped with PostgreSQL SQLSTATE {exception.SqlState}. Check the source schema and isolated destination.");
        return 1;
    }
    catch (SqlException exception)
    {
        Console.Error.WriteLine($"Import stopped with SQL Server error {exception.Number}. Check the source database and permissions.");
        return 1;
    }
    catch (Exception exception)
    {
        Console.Error.WriteLine($"Import stopped ({exception.GetType().Name}). Do not use the destination as a production database.");
        return 1;
    }
}

static async Task RequireSourceVersionAsync(SqlConnection source, SqlTransaction transaction)
{
    await using var command = new SqlCommand(
        "SELECT MAX(MigrationId) FROM dbo.__EFMigrationsHistory", source, transaction);
    var migration = await command.ExecuteScalarAsync();
    if (!Equals(migration, "20261220005155_AllowUnlimitedFlashSaleQuota"))
        throw new InvalidOperationException("Unexpected SQL Server migration history.");
}

static async Task<SortedDictionary<string, List<Column>>> ReadTargetTablesAsync(NpgsqlConnection target,
    NpgsqlTransaction transaction)
{
    await using var command = new NpgsqlCommand("""
        SELECT c.table_name, c.column_name, c.data_type, c.is_identity
        FROM information_schema.columns c
        JOIN information_schema.tables t
          ON t.table_schema = c.table_schema AND t.table_name = c.table_name
        WHERE c.table_schema = 'public' AND t.table_type = 'BASE TABLE'
          AND c.table_name <> '__EFMigrationsHistory'
          AND c.is_generated = 'NEVER' AND c.column_name <> 'RowVersion'
        ORDER BY c.table_name, c.ordinal_position
        """, target, transaction);
    var tables = new SortedDictionary<string, List<Column>>(StringComparer.Ordinal);
    await using var reader = await command.ExecuteReaderAsync();
    while (await reader.ReadAsync())
    {
        var table = reader.GetString(0);
        if (!tables.TryGetValue(table, out var columns))
            tables.Add(table, columns = []);
        columns.Add(new Column(reader.GetString(1), reader.GetString(2), reader.GetString(3) == "YES"));
    }
    if (tables.Count == 0) throw new InvalidOperationException("The target schema has no tables.");
    return tables;
}

static async Task CheckSourceTablesAsync(SqlConnection source, SqlTransaction transaction,
    SortedDictionary<string, List<Column>> target)
{
    await using var command = new SqlCommand("""
        SELECT t.name, c.name
        FROM sys.tables t
        JOIN sys.columns c ON c.object_id = t.object_id
        WHERE SCHEMA_NAME(t.schema_id) = 'dbo' AND t.name <> '__EFMigrationsHistory'
            AND c.is_computed = 0 AND c.name <> 'RowVersion'
        """, source, transaction);
    var sourceColumns = new HashSet<(string Table, string Column)>();
    await using var reader = await command.ExecuteReaderAsync();
    while (await reader.ReadAsync())
        sourceColumns.Add((reader.GetString(0), reader.GetString(1)));
    if (!sourceColumns.SetEquals(target.SelectMany(pair => pair.Value.Select(column => (pair.Key, column.Name)))))
        throw new InvalidOperationException("SQL Server and PostgreSQL writable columns differ.");
}

static async Task<List<string>> OrderByDependenciesAsync(NpgsqlConnection target, NpgsqlTransaction transaction,
    SortedDictionary<string, List<Column>> tables)
{
    var dependencies = tables.Keys.ToDictionary(x => x, _ => new HashSet<string>(StringComparer.Ordinal));
    await using (var command = new NpgsqlCommand("""
        SELECT child.relname, parent.relname
        FROM pg_constraint c
        JOIN pg_class child ON child.oid = c.conrelid
        JOIN pg_class parent ON parent.oid = c.confrelid
        JOIN pg_namespace n ON child.relnamespace = n.oid
        WHERE c.contype = 'f' AND n.nspname = 'public' AND child.oid <> parent.oid
        """, target, transaction))
    await using (var reader = await command.ExecuteReaderAsync())
        while (await reader.ReadAsync())
            dependencies[reader.GetString(0)].Add(reader.GetString(1));

    var executionOrder = new List<string>();
    var added = new HashSet<string>(StringComparer.Ordinal);
    while (executionOrder.Count < tables.Count)
    {
        var next = tables.Keys.FirstOrDefault(x => !added.Contains(x) && dependencies[x].IsSubsetOf(added));
        if (next is null) throw new InvalidOperationException("The schema has an unexpected foreign-key cycle.");
        executionOrder.Add(next);
        added.Add(next);
    }
    return executionOrder;
}

static async Task<long> ImportTableAsync(SqlConnection source, SqlTransaction sourceTransaction,
    NpgsqlConnection target, NpgsqlTransaction targetTransaction, string table, List<Column> columns)
{
    var names = string.Join(", ", columns.Select(column => Quote(column.Name)));
    await using var select = new SqlCommand($"SELECT {names} FROM [dbo].{Quote(table)}", source, sourceTransaction);
    select.CommandTimeout = 180;
    long count = 0;
    await using (var reader = await select.ExecuteReaderAsync())
    await using (var copy = await target.BeginBinaryImportAsync($"COPY {Qualified(table)} ({names}) FROM STDIN (FORMAT BINARY)"))
    {
        while (await reader.ReadAsync())
        {
            await copy.StartRowAsync();
            for (var i = 0; i < columns.Count; i++)
            {
                if (await reader.IsDBNullAsync(i))
                    await copy.WriteNullAsync();
                else
                    await WriteAsync(copy, columns[i], reader.GetValue(i));
            }
            count++;
        }
        if (await copy.CompleteAsync() != (ulong)count)
            throw new InvalidOperationException("The COPY count differs from the source.");
    }

    await using var verify = new NpgsqlCommand($"SELECT count(*) FROM {Qualified(table)}", target, targetTransaction);
    if (!Equals(await verify.ExecuteScalarAsync(), count))
        throw new InvalidOperationException("The destination count differs from the source.");
    foreach (var key in columns.Where(column => column.Identity))
    {
        await using var identity = new SqlCommand(
            "SELECT CONVERT(bigint, c.last_value) FROM sys.identity_columns c WHERE c.object_id = OBJECT_ID(@table) AND c.name = @column",
            source, sourceTransaction);
        identity.Parameters.AddWithValue("@table", "dbo." + table);
        identity.Parameters.AddWithValue("@column", key.Name);
        var sourcePosition = await identity.ExecuteScalarAsync();
        await using var sequence = new NpgsqlCommand($"""
            SELECT setval(pg_get_serial_sequence(@table, @column),
                GREATEST(COALESCE(MAX({Quote(key.Name)}), 1), @position),
                COUNT(*) > 0 OR @called)
            FROM {Qualified(table)}
            """, target, targetTransaction);
        sequence.Parameters.AddWithValue("table", Qualified(table));
        sequence.Parameters.AddWithValue("column", key.Name);
        sequence.Parameters.AddWithValue("position", sourcePosition is long last ? last : 1L);
        sequence.Parameters.AddWithValue("called", sourcePosition is long);
        await sequence.ExecuteScalarAsync();
    }
    return count;
}

static async Task WriteAsync(NpgsqlBinaryImporter copy, Column column, object value)
{
    switch (column.Type)
    {
        case "character varying": case "text":
            await copy.WriteAsync((string)value, NpgsqlDbType.Text);
            break;
        case "boolean": await copy.WriteAsync((bool)value, NpgsqlDbType.Boolean); break;
        case "integer": await copy.WriteAsync(Convert.ToInt32(value), NpgsqlDbType.Integer); break;
        case "smallint": await copy.WriteAsync(Convert.ToInt16(value), NpgsqlDbType.Smallint); break;
        case "bigint": await copy.WriteAsync(value is DateTime dateTime ? dateTime.Ticks : Convert.ToInt64(value), NpgsqlDbType.Bigint); break;
        case "numeric": await copy.WriteAsync((decimal)value, NpgsqlDbType.Numeric); break;
        case "uuid": await copy.WriteAsync((Guid)value, NpgsqlDbType.Uuid); break;
        case "bytea": await copy.WriteAsync((byte[])value, NpgsqlDbType.Bytea); break;
        case "date": await copy.WriteAsync(DateOnly.FromDateTime((DateTime)value), NpgsqlDbType.Date); break;
        case "timestamp with time zone":
            var timestamp = value is DateTimeOffset offset ? offset.UtcDateTime : DateTime.SpecifyKind((DateTime)value, DateTimeKind.Utc);
            await copy.WriteAsync(timestamp, NpgsqlDbType.TimestampTz);
            break;
        default: throw new InvalidOperationException($"Unsupported target type {column.Type}.");
    }
}

static async Task CheckTotalsAsync(SqlConnection source, SqlTransaction sourceTransaction,
    NpgsqlConnection target, NpgsqlTransaction targetTransaction)
{
    const string totals = """
        SELECT COALESCE(SUM("Subtotal"), 0), COALESCE(SUM("ShippingFee"), 0),
            COALESCE(SUM("DiscountAmount"), 0), COALESCE(SUM("TotalAmount"), 0)
        FROM "Orders"
        """;
    await using var readSource = new SqlCommand(totals, source, sourceTransaction);
    await using var readTarget = new NpgsqlCommand(totals, target, targetTransaction);
    await using var a = await readSource.ExecuteReaderAsync();
    await using var b = await readTarget.ExecuteReaderAsync();
    if (!await a.ReadAsync() || !await b.ReadAsync() || Enumerable.Range(0, a.FieldCount).Any(i => a.GetDecimal(i) != b.GetDecimal(i)))
        throw new InvalidOperationException("Order amounts differ after the import.");
}

static string Require(string key) => Environment.GetEnvironmentVariable(key)
    ?? throw new InvalidOperationException($"Missing {key}.");

static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";
static string Qualified(string table) => "public." + Quote(table);

internal sealed record Column(string Name, string Type, bool Identity);
