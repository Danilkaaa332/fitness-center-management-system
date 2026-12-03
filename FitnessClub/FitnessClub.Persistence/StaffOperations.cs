using FitnessClub.Contracts;
using Npgsql;

namespace FitnessClub.Persistence;

public record StaffAccount(StaffDto Staff, string PasswordHash, int Version);

public sealed partial class PostgresFitnessRepository
{
    private const string StaffColumns = "id,login,role,enabled,(password_hash=''),version";
    private static StaffDto Staff(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetBoolean(3), r.GetBoolean(4), Version: r.GetInt64(5));
    private static StaffAccount Account(NpgsqlDataReader r) => new(Staff(r), r.GetString(6), r.GetInt32(7));

    public StaffAccount? GetAccount(string login) => Find("SELECT " + StaffColumns +
        ",password_hash,session_version FROM employees WHERE lower(login)=lower($1)", Account, login);
    public StaffAccount? GetAccount(Guid id) => Find("SELECT " + StaffColumns +
        ",password_hash,session_version FROM employees WHERE id=$1", Account, id);
    public List<StaffDto> GetEmployees() => List("SELECT " + StaffColumns + " FROM employees ORDER BY lower(login)", Staff);

    private static void LockStaff(NpgsqlConnection c, NpgsqlTransaction t)
    {
        using var cmd = Command(c, t, "SELECT pg_advisory_xact_lock(817241916)");
        cmd.ExecuteNonQuery();
    }

    public void BootstrapAdmin(string login, Func<string> passwordHash)
    {
        Write((c, t) =>
        {
            LockStaff(c, t);
            using var exists = Command(c, t, "SELECT EXISTS(SELECT 1 FROM employees)");
            if ((bool)exists.ExecuteScalar()!) return 0;
            using var cmd = Command(c, t, "INSERT INTO employees(login,role,password_hash) VALUES($1,'Admin',$2)", login, passwordHash());
            return cmd.ExecuteNonQuery();
        });
    }
    private static StaffAccount? PendingAdmin(NpgsqlConnection c, NpgsqlTransaction t)
    {
        using var cmd = Command(c, t, "SELECT " + StaffColumns +
            ",password_hash,session_version FROM employees WHERE enabled AND role='Admin' " +
            "AND EXISTS(SELECT 1 FROM club_instance WHERE NOT admin_setup_completed) " +
            "ORDER BY (lower(login)='admin') DESC, lower(login),id LIMIT 1 FOR UPDATE");
        return One(cmd, Account);
    }

    public string? GetPendingAdmin(Func<string, bool> matchesTemporaryPassword) => Write((c, t) =>
    {
        LockStaff(c, t);
        var account = PendingAdmin(c, t);
        return account is not null && matchesTemporaryPassword(account.PasswordHash) ? account.Staff.Login : null;
    });

    public string CompleteAdminSetup(Func<string, bool> matchesTemporaryPassword, string newHash) => Write((c, t) =>
    {
        LockStaff(c, t);
        var account = PendingAdmin(c, t);
        if (account is null || !matchesTemporaryPassword(account.PasswordHash))
            throw new DataConflictException("Первоначальная настройка уже завершена. Войдите с действующим паролем.");
        using var update = Command(c, t, "UPDATE employees SET password_hash=$2,session_version=session_version+1 WHERE id=$1", account.Staff.Id, newHash);
        update.ExecuteNonQuery();
        using var finish = Command(c, t, "UPDATE club_instance SET admin_setup_completed=true,initial_login_shown=true");
        finish.ExecuteNonQuery();
        return account.Staff.Login;
    });

    public StaffDto SaveEmployee(Guid? id, StaffRequest r, string? hash)
    {
        if (string.IsNullOrWhiteSpace(r.Login) || r.Login.Trim().Length > 80 || r.Role is not (StaffRoles.Admin or StaffRoles.Reception))
            throw new ArgumentException("Проверьте логин (1–80 символов) и роль.");
        if (!id.HasValue && hash is null) throw new ArgumentException("Для новой учётной записи нужен пароль.");
        try
        {
            return Write((c, t) =>
            {
                LockStaff(c, t);
                if (id is Guid existingId)
                {
                    using var existing = Command(c, t, "SELECT " + StaffColumns + " FROM employees WHERE id=$1 FOR UPDATE", existingId);
                    var old = One(existing, Staff) ?? throw new MissingRecordException("Сотрудник не найден.");
                    if (r.Version != old.Version) throw new DataConflictException("Учётная запись изменена другим сотрудником. Обновите данные.");
                    if (hash is null && old.Login == r.Login.Trim() && old.Role == r.Role && old.Enabled == r.Enabled) return old;
                }
                if (id.HasValue && (!r.Enabled || r.Role != StaffRoles.Admin))
                {
                    using var count = Command(c, t, "SELECT EXISTS(SELECT 1 FROM employees WHERE enabled AND role='Admin' AND password_hash<>'' AND id<>$1)", id.Value);
                    if (!(bool)count.ExecuteScalar()!) throw new DataConflictException("Должен остаться хотя бы один действующий администратор.");
                }
                var sql = id.HasValue ? """
                    UPDATE employees SET login=$2,role=$3,enabled=$4,password_hash=coalesce(nullif($5,''),password_hash),
                        session_version=session_version+1 WHERE id=$1
                    """ : "INSERT INTO employees(id,login,role,enabled,password_hash) VALUES ($1,$2,$3,$4,$5)";
                using var cmd = Command(c, t, sql + " RETURNING " + StaffColumns, id ?? Guid.NewGuid(), r.Login.Trim(), r.Role, r.Enabled, hash ?? "");
                return One(cmd, Staff) ?? throw new MissingRecordException("Сотрудник не найден.");
            });
        }
        catch (PostgresException ex) when (ex.ConstraintName == "ux_employees_login")
        { throw new DataConflictException("Этот логин уже занят."); }
    }

    public List<AuditEventDto> Audit(long? before, int limit) => List("""
        SELECT id,changed_at,actor_login,entity,entity_id,action,old_values::text,new_values::text
        FROM audit_events WHERE id<$1 ORDER BY id DESC LIMIT $2
        """, r => new AuditEventDto(r.GetInt64(0), r.GetFieldValue<DateTimeOffset>(1), r.GetString(2),
            r.GetString(3), r.GetGuid(4), r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6), r.IsDBNull(7) ? null : r.GetString(7)),
        before ?? long.MaxValue, Math.Clamp(limit, 1, 100));
}
