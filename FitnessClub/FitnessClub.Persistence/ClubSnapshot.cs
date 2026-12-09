using System.Data;
using System.Text;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;

namespace FitnessClub.Persistence;

public static class ClubSnapshot
{
    private sealed record Table(string Name, string Columns, string? ExtraTarget = null, string? ExtraValue = null);
    private static readonly Table[] Legacy =
    [
        new("customers", "id,full_name,phone,birth_date"),
        new("memberships", "id,customer_id,type,start_date,end_date,price,status", "sold_at", "NULL"),
        new("visits", "id,customer_id,membership_id,visit_date,status")
    ];
    private static readonly Table[] Modern =
    [
        new("customers", "id,full_name,phone,birth_date,archived_at,status"),
        new("employees", "id,login,role,enabled", "password_hash", "''"),
        new("tariffs", "id,name,duration_days,price,active"),
        new("memberships", "id,customer_id,type,start_date,end_date,price,status,tariff_id,request_id,sold_at,previous_status"),
        new("visits", "id,customer_id,membership_id,visit_date,status"),
        new("refunds", "id,membership_id,amount,reason,returned_at"),
        new("audit_events", "id,changed_at,actor_id,actor_login,entity,entity_id,action,old_values,new_values")
    ];
    private static readonly Table[] Current =
    [
        .. Modern.Take(5),
        new("workouts", "id,customer_id,workout_type,scheduled_at,status,notes,version"),
        .. Modern.Skip(5)
    ];
    private const string Format = "fitnessclub-data";
    private const int BatchSize = 250;

    private static string Header(int schema) => JsonSerializer.Serialize(new { format = Format, version = 1, schema });
    private static string RowQuery(Table t) => $"SELECT row_to_json(r)::text FROM (SELECT {t.Columns} FROM {t.Name} ORDER BY id) r";

    public static void WriteExportSql(string path)
    {
        using var writer = new StreamWriter(path, false, new UTF8Encoding(false)) { NewLine = "\n" };
        writer.WriteLine(@"\set ON_ERROR_STOP on");
        writer.WriteLine("BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ READ ONLY;");
        writer.WriteLine("SET LOCAL TIME ZONE 'UTC';");
        writer.WriteLine(@"SELECT to_regclass('employees') IS NOT NULL AS modern, to_regclass('workouts') IS NOT NULL AS has_workouts \gset");
        writer.WriteLine(@"\if :has_workouts");
        writer.WriteLine($"SELECT '{Header(3)}';");
        foreach (var table in Current)
        {
            writer.WriteLine($"SELECT '{{\"table\":\"{table.Name}\",\"rows\":' || count(*)::text || '}}' FROM {table.Name};");
            writer.WriteLine(RowQuery(table) + ";");
        }
        writer.WriteLine(@"\elif :modern");
        writer.WriteLine($"SELECT '{Header(2)}';");
        foreach (var table in Modern)
        {
            writer.WriteLine($"SELECT '{{\"table\":\"{table.Name}\",\"rows\":' || count(*)::text || '}}' FROM {table.Name};");
            writer.WriteLine(RowQuery(table) + ";");
        }
        writer.WriteLine(@"\else");
        writer.WriteLine($"SELECT '{Header(1)}';");
        foreach (var table in Legacy)
        {
            writer.WriteLine($"SELECT '{{\"table\":\"{table.Name}\",\"rows\":' || count(*)::text || '}}' FROM {table.Name};");
            writer.WriteLine(RowQuery(table) + ";");
        }
        writer.WriteLine(@"\endif");
        writer.WriteLine("SELECT '{\"complete\":true}';");
        writer.WriteLine("COMMIT;");
    }

    public static void Export(string connectionString, string destination, Func<NpgsqlConnection, string?>? identity = null, string? expectedIdentity = null)
    {
        var path = Path.GetFullPath(destination);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using var db = new NpgsqlConnection(connectionString);
            db.Open();
            if (identity is not null && (string.IsNullOrEmpty(expectedIdentity) || identity(db) != expectedIdentity))
                throw new InvalidOperationException("Выбранная база изменилась; экспорт отменён.");
            using var tx = db.BeginTransaction(IsolationLevel.RepeatableRead);
            using (var readOnly = new NpgsqlCommand("SET TRANSACTION READ ONLY", db, tx)) readOnly.ExecuteNonQuery();
            using (var timezone = new NpgsqlCommand("SET LOCAL TIME ZONE 'UTC'", db, tx)) timezone.ExecuteNonQuery();
            using var detect = new NpgsqlCommand("SELECT to_regclass('employees') IS NOT NULL", db, tx);
            var modern = (bool)detect.ExecuteScalar()!;
            using var workoutDetect = new NpgsqlCommand("SELECT to_regclass('workouts') IS NOT NULL", db, tx);
            var hasWorkouts = (bool)workoutDetect.ExecuteScalar()!;
            var schema = hasWorkouts ? 3 : modern ? 2 : 1;
            var selectedTables = schema switch { 1 => Legacy, 2 => Modern, _ => Current };
            using (var writer = new StreamWriter(new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None), new UTF8Encoding(false)) { NewLine = "\n" })
            {
                writer.WriteLine(Header(schema));
                foreach (var table in selectedTables)
                {
                    using var count = new NpgsqlCommand($"SELECT count(*) FROM {table.Name}", db, tx);
                    writer.WriteLine(JsonSerializer.Serialize(new { table = table.Name, rows = (long)count.ExecuteScalar()! }));
                    using var rows = new NpgsqlCommand(RowQuery(table), db, tx);
                    using var reader = rows.ExecuteReader();
                    while (reader.Read()) writer.WriteLine(reader.GetString(0));
                }
                writer.WriteLine("""{"complete":true}""");
            }
            tx.Commit();
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    private static JsonDocument Line(StreamReader input) =>
        JsonDocument.Parse(input.ReadLine() ?? throw new InvalidDataException("Снимок базы оборван."));

    internal static void Import(string path, NpgsqlConnection db, NpgsqlTransaction tx, Func<string> adminHash)
    {
        using var input = new StreamReader(path, new UTF8Encoding(false, true));
        using var header = Line(input);
        var h = header.RootElement;
        if (h.GetProperty("format").GetString() != Format || h.GetProperty("version").GetInt32() != 1)
            throw new InvalidDataException("Неизвестный формат снимка FitnessClub.");
        var schema = h.GetProperty("schema").GetInt32();
        var tables = schema switch
        {
            1 => Legacy, 2 => Modern, 3 => Current,
            _ => throw new InvalidDataException("Версия схемы снимка не поддерживается.")
        };
        var audited = Current.Where(t => t.Name != "audit_events").ToArray();
        foreach (var t in audited) Sql(db, tx, $"ALTER TABLE {t.Name} DISABLE TRIGGER USER");
        if (schema >= 2) Sql(db, tx, "DELETE FROM tariffs");
        foreach (var table in tables)
        {
            using var section = Line(input);
            var s = section.RootElement;
            if (s.GetProperty("table").GetString() != table.Name || !s.GetProperty("rows").TryGetInt64(out var count) || count < 0)
                throw new InvalidDataException($"Некорректный раздел снимка {table.Name}.");
            LoadRows(input, table, count, db, tx);
        }
        using var footer = Line(input);
        if (!footer.RootElement.GetProperty("complete").GetBoolean() || input.ReadLine() != null)
            throw new InvalidDataException("Некорректное окончание снимка базы.");

        // During bulk import user triggers are disabled for performance. Re-check the
        // business invariants explicitly before restoring normal trigger behaviour.
        ValidateImportedBusinessRules(db, tx);

        Sql(db, tx, """
            SELECT setval(pg_get_serial_sequence('audit_events','id'), coalesce(max(id),1), max(id) IS NOT NULL)
            FROM audit_events
            """);
        SetLocalAdmin(db, tx, adminHash());
        foreach (var t in audited) Sql(db, tx, $"ALTER TABLE {t.Name} ENABLE TRIGGER USER");
        Sql(db, tx, """
            UPDATE memberships m SET status='Blocked', previous_status=NULL
            WHERE status <> 'Blocked' AND EXISTS (SELECT 1 FROM refunds r WHERE r.membership_id=m.id GROUP BY r.membership_id HAVING sum(r.amount)>=m.price)
            """);
    }

    private static void ValidateImportedBusinessRules(NpgsqlConnection db, NpgsqlTransaction tx)
    {
        using (var duplicatePhones = new NpgsqlCommand("""
            SELECT EXISTS (
                SELECT fitness_normalize_phone(phone)
                FROM customers
                WHERE archived_at IS NULL AND fitness_normalize_phone(phone) <> ''
                GROUP BY fitness_normalize_phone(phone)
                HAVING count(*) > 1
            )
            """, db, tx))
        {
            if ((bool)duplicatePhones.ExecuteScalar()!)
                throw new InvalidDataException("Снимок содержит дубли неархивированных карточек клиентов по нормализованному телефону. Исправьте дубли в исходной базе и создайте резервную копию повторно.");
        }

        using (var overlappingMemberships = new NpgsqlCommand("""
            SELECT EXISTS (
                SELECT 1
                FROM memberships a
                JOIN memberships b ON b.customer_id = a.customer_id AND b.id > a.id
                WHERE a.status IN ('Active','Frozen')
                  AND b.status IN ('Active','Frozen')
                  AND a.start_date <= b.end_date
                  AND a.end_date >= b.start_date
            )
            """, db, tx))
        {
            if ((bool)overlappingMemberships.ExecuteScalar()!)
                throw new InvalidDataException("Снимок содержит пересекающиеся активные или замороженные абонементы одного клиента. Исправьте данные в исходной базе и создайте резервную копию повторно.");
        }
    }

    private static void LoadRows(StreamReader input, Table table, long count, NpgsqlConnection db, NpgsqlTransaction tx)
    {
        var target = table.Columns + (table.ExtraTarget == null ? "" : "," + table.ExtraTarget);
        var values = table.Columns + (table.ExtraValue == null ? "" : "," + table.ExtraValue);
        var identity = table.Name == "audit_events" ? "OVERRIDING SYSTEM VALUE" : "";
        using var insert = new NpgsqlCommand($"""
            INSERT INTO {table.Name} ({target}) {identity}
            SELECT {values} FROM jsonb_populate_recordset(NULL::{table.Name}, $1)
            """, db, tx);
        var data = insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Jsonb });
        var columns = table.Columns.Split(',');
        while (count > 0)
        {
            var batch = new StringBuilder("[");
            var size = 0;
            while (count > 0 && size < BatchSize && batch.Length < 1024 * 1024)
            {
                var line = input.ReadLine() ?? throw new InvalidDataException("В снимке не хватает строк.");
                using var record = JsonDocument.Parse(line);
                var row = record.RootElement;
                if (row.ValueKind != JsonValueKind.Object || columns.Any(c => !row.TryGetProperty(c, out _)) ||
                    row.EnumerateObject().Count() != columns.Length)
                    throw new InvalidDataException($"Строка не соответствует таблице {table.Name}.");
                if (size++ > 0) batch.Append(',');
                batch.Append(line);
                count--;
            }
            data.Value = batch.Append(']').ToString();
            if (insert.ExecuteNonQuery() != size) throw new InvalidDataException($"Ошибка переноса строк {table.Name}.");
        }
    }

    private static void SetLocalAdmin(NpgsqlConnection db, NpgsqlTransaction tx, string hash)
    {
        using var update = new NpgsqlCommand("""
            UPDATE employees SET password_hash=$1 WHERE id = (
                SELECT id FROM employees WHERE enabled AND role='Admin'
                ORDER BY (lower(login)='admin') DESC, lower(login),id LIMIT 1)
            """, db, tx);
        update.Parameters.AddWithValue(hash);
        if (update.ExecuteNonQuery() > 0) return;
        using var add = new NpgsqlCommand("""
            INSERT INTO employees(login,role,password_hash)
            SELECT CASE WHEN EXISTS(SELECT 1 FROM employees WHERE lower(login)='admin')
                        THEN 'local-' || gen_random_uuid()::text ELSE 'admin' END, 'Admin', $1
            """, db, tx);
        add.Parameters.AddWithValue(hash);
        add.ExecuteNonQuery();
    }

    private static void Sql(NpgsqlConnection db, NpgsqlTransaction tx, string sql)
    {
        using var command = new NpgsqlCommand(sql, db, tx);
        command.ExecuteNonQuery();
    }
}
