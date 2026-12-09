using FitnessClub.Contracts;
using Npgsql;

namespace FitnessClub.Persistence;

public sealed partial class PostgresFitnessRepository(NpgsqlDataSource source, Func<StaffDto?> currentStaff) : IFitnessRepository
{
    private const string CustomerColumns = "id,full_name,phone,birth_date,status,version";
    private const string MemberColumns = "id,customer_id,type,start_date,end_date,price,status";
    private const string VisitColumns = "id,customer_id,membership_id,visit_date,status,version";

    private static CustomerDto Customer(NpgsqlDataReader r) =>
        new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetDateTime(3), r.GetString(4), r.GetInt64(5));
    private static MembershipDto Membership(NpgsqlDataReader r) =>
        new(r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetDateTime(3), r.GetDateTime(4), r.GetDecimal(5), r.GetString(6));
    private static VisitDto Visit(NpgsqlDataReader r) =>
        new(r.GetGuid(0), r.GetGuid(1), r.GetGuid(2), r.GetDateTime(3), r.GetString(4), r.GetInt64(5));

    private static NpgsqlCommand Command(NpgsqlConnection connection, NpgsqlTransaction? tx, string sql, params object[] args)
    {
        var command = new NpgsqlCommand(sql, connection, tx);
        foreach (var value in args) command.Parameters.AddWithValue(value);
        return command;
    }

    private static T? One<T>(NpgsqlCommand command, Func<NpgsqlDataReader, T> map) where T : class
    {
        using var reader = command.ExecuteReader();
        return reader.Read() ? map(reader) : null;
    }

    private List<T> List<T>(string sql, Func<NpgsqlDataReader, T> map, params object[] args)
    {
        using var connection = source.OpenConnection();
        using var command = Command(connection, null, sql, args);
        using var reader = command.ExecuteReader();
        var rows = new List<T>();
        while (reader.Read()) rows.Add(map(reader));
        return rows;
    }

    private T? Find<T>(string sql, Func<NpgsqlDataReader, T> map, params object[] args) where T : class
    {
        using var connection = source.OpenConnection();
        using var command = Command(connection, null, sql, args);
        return One(command, map);
    }

    private T Write<T>(Func<NpgsqlConnection, NpgsqlTransaction, T> action)
    {
        using var connection = source.OpenConnection();
        using var tx = connection.BeginTransaction();
        using var actor = ActorCommand(connection, tx);
        actor.ExecuteNonQuery();
        var result = action(connection, tx);
        tx.Commit();
        return result;
    }

    private NpgsqlCommand ActorCommand(NpgsqlConnection connection, NpgsqlTransaction tx)
    {
        var staff = currentStaff();
        return Command(connection, tx, "SELECT set_config('fitness.actor_id',$1,true), set_config('fitness.actor_login',$2,true)",
            staff?.Id.ToString() ?? "", staff?.Login ?? "Система");
    }

    public CustomerDto SaveCustomer(CustomerDto customer, bool create) => Write((connection, tx) =>
    {
        var birth = DateOnly.FromDateTime(customer.BirthDate);
        if (create)
        {
            LockRequest(connection, tx, customer.Id);
            using var prior = Command(connection, tx, "SELECT full_name,phone,birth_date FROM customer_requests WHERE id=$1", customer.Id);
            bool replay;
            using (var r = prior.ExecuteReader())
            {
                replay = r.Read();
                if (replay && (r.GetString(0) != customer.FullName || r.GetString(1) != customer.Phone || r.GetFieldValue<DateOnly>(2) != birth))
                    throw new DataConflictException("Номер операции уже использован для другой карточки.");
            }
            if (replay)
            {
                using var existing = Command(connection, tx, "SELECT " + CustomerColumns + " FROM customers WHERE id=$1", customer.Id);
                return One(existing, Customer)!;
            }
            using var insert = Command(connection, tx, "INSERT INTO customers(id,full_name,phone,birth_date) VALUES ($1,$2,$3,$4) RETURNING " + CustomerColumns, customer.Id, customer.FullName, customer.Phone, birth);
            var saved = One(insert, Customer)!;
            using var record = Command(connection, tx, "INSERT INTO customer_requests(id,customer_id,full_name,phone,birth_date) VALUES ($1,$1,$2,$3,$4)", customer.Id, customer.FullName, customer.Phone, birth);
            record.ExecuteNonQuery();
            return saved;
        }
        using var lockRow = Command(connection, tx, "SELECT " + CustomerColumns + " FROM customers WHERE id=$1 AND archived_at IS NULL FOR UPDATE", customer.Id);
        var current = One(lockRow, Customer) ?? throw new MissingRecordException("Клиент уже удалён.");
        if (current.Version != customer.Version) throw new DataConflictException("Карточка изменена другим сотрудником. Обновите данные и повторите правку.");
        using var history = Command(connection, tx, "SELECT EXISTS(SELECT 1 FROM memberships WHERE customer_id=$1 AND start_date<$2) OR EXISTS(SELECT 1 FROM visits WHERE customer_id=$1 AND visit_date::date<$2)", customer.Id, birth);
        if (birth != DateOnly.FromDateTime(current.BirthDate) && (bool)history.ExecuteScalar()!) throw new DataConflictException("Дата рождения позже существующего абонемента или посещения.");
        using var cmd = Command(connection, tx, "UPDATE customers SET full_name=$2,phone=$3,birth_date=$4 WHERE id=$1 RETURNING " + CustomerColumns, customer.Id, customer.FullName, customer.Phone, birth);
        return One(cmd, Customer)!;
    });

    public Guid DatabaseId()
    {
        using var cmd = source.CreateCommand("SELECT id FROM club_instance");
        return (Guid)cmd.ExecuteScalar()!;
    }

    public CustomerDto? GetCustomer(Guid id) => Find("SELECT " + CustomerColumns + " FROM customers WHERE id=$1 AND archived_at IS NULL", Customer, id);

    public IReadOnlyList<CustomerDto> SearchCustomers(string? query) => FindCustomers(query, false);

    public IReadOnlyList<CustomerDto> FindCustomers(string? query, bool archived)
    {
        var q = query?.Trim() ?? "";
        var phone = q.All(c => char.IsAsciiDigit(c) || " +()-".Contains(c)) ? ClubRules.PhoneDigits(q) : "";
        if (phone.Length == 11 && phone.StartsWith('8')) phone = "7" + phone[1..];
        return List("SELECT " + CustomerColumns + """
             FROM customers WHERE (archived_at IS NOT NULL)=$3 AND (strpos(lower(full_name),lower($1))>0 OR strpos(lower(phone),lower($1))>0
               OR ($2 <> '' AND strpos(regexp_replace(regexp_replace(phone,'[^0-9]','','g'),'^8([0-9]{10})$','7\1'),$2)>0))
             ORDER BY full_name,id
            """, Customer, q, phone, archived);
    }

    public bool DeleteCustomer(Guid id) => Write((c, t) =>
    {
        using var entry = Command(c, t, "SELECT id FROM customers WHERE id=$1 AND archived_at IS NULL FOR UPDATE", id);
        if (entry.ExecuteScalar() is null) return false;
        using var history = Command(c, t, """
            SELECT EXISTS(SELECT 1 FROM memberships WHERE customer_id=$1 AND status IN ('Active','Frozen') AND end_date >= $2)
            """, id, DateOnly.FromDateTime(ClubRules.Today));
        if ((bool)history.ExecuteScalar()!) throw new DataConflictException("Нельзя перенести в архив клиента с действующим, будущим или замороженным абонементом.");
        using var archive = Command(c, t, "UPDATE customers SET archived_at=now() WHERE id=$1", id);
        return archive.ExecuteNonQuery() == 1;
    });

    public CustomerDto RestoreCustomer(Guid id) => Write((c, t) =>
    {
        using var cmd = Command(c, t, "UPDATE customers SET archived_at=NULL WHERE id=$1 AND archived_at IS NOT NULL RETURNING " + CustomerColumns, id);
        return One(cmd, Customer) ?? throw new MissingRecordException("Карточка не найдена в архиве.");
    });

    public CustomerDto SetCustomerStatus(Guid id, bool blocked) => Write((c, t) =>
    {
        using var cmd = Command(c, t, "UPDATE customers SET status=$2 WHERE id=$1 AND archived_at IS NULL RETURNING " + CustomerColumns,
            id, blocked ? CustomerStatuses.Blocked : CustomerStatuses.Active);
        return One(cmd, Customer) ?? throw new MissingRecordException("Клиент не найден.");
    });

    public void AddMembership(MembershipDto m) => Write((c, t) =>
    {
        EnsureCustomerActive(c, t, m.CustomerId, m.StartDate);
        using var cmd = Command(c, t, "INSERT INTO memberships(id,customer_id,type,start_date,end_date,price,status) VALUES ($1,$2,$3,$4,$5,$6,$7)",
            m.Id, m.CustomerId, m.Type, DateOnly.FromDateTime(m.StartDate), DateOnly.FromDateTime(m.EndDate), m.Price, m.Status);
        return cmd.ExecuteNonQuery();
    });

    private static void EnsureCustomerActive(NpgsqlConnection c, NpgsqlTransaction t, Guid id, DateTime start)
    {
        using var cmd = Command(c, t, "SELECT " + CustomerColumns + " FROM customers WHERE id=$1 AND archived_at IS NULL FOR UPDATE", id);
        var customer = One(cmd, Customer) ?? throw new MissingRecordException("Клиент не найден.");
        if (customer.Status != CustomerStatuses.Active) throw new DataConflictException("Клиент заблокирован.");
        if (start.Date < customer.BirthDate.Date) throw new ArgumentException("Дата начала раньше даты рождения клиента.");
    }

    public MembershipDto? GetMembership(Guid id) => Find("SELECT " + MemberColumns + " FROM memberships WHERE id=$1", Membership, id);
    public IReadOnlyList<MembershipDto> GetMemberships(Guid? customerId = null)
    {
        var sql = "SELECT " + MemberColumns + " FROM memberships";
        const string order = " ORDER BY start_date DESC,id";
        return customerId is Guid id ? List(sql + " WHERE customer_id=$1" + order, Membership, id) : List(sql + order, Membership);
    }
    public bool CancelMembership(Guid id) => Write((c, t) =>
    {
        using var read = Command(c, t, "SELECT status,previous_status FROM memberships WHERE id=$1 FOR UPDATE", id);
        using var reader = read.ExecuteReader();
        if (!reader.Read()) return false;
        var status = reader.GetString(0);
        reader.Close();
        if (status == MembershipStatuses.Blocked)
            throw new DataConflictException("Абонемент уже отменён или заблокирован возвратом.");
        using var cmd = Command(c, t, "UPDATE memberships SET previous_status=$2,status='Blocked' WHERE id=$1", id, status);
        return cmd.ExecuteNonQuery() == 1;
    });

    public IReadOnlyList<VisitDto> GetVisits() => List("SELECT " + VisitColumns + " FROM visits ORDER BY visit_date DESC,id", Visit);
    public VisitDto? GetVisit(Guid id) => Find("SELECT " + VisitColumns + " FROM visits WHERE id=$1", Visit, id);

    public MembershipDto RestoreMembership(Guid id) => Write((c, t) =>
    {
        using var owner = Command(c, t, "SELECT c.id FROM customers c JOIN memberships m ON m.customer_id=c.id WHERE m.id=$1 AND c.archived_at IS NULL FOR UPDATE OF c", id);
        if (owner.ExecuteScalar() is null)
        {
            using var checkOwner = Command(c, t, "SELECT 1 FROM memberships WHERE id=$1", id);
            if (checkOwner.ExecuteScalar() is null) throw new MissingRecordException("Абонемент не найден.");
            throw new DataConflictException("Сначала восстановите карточку клиента из архива.");
        }
        using var locked = Command(c, t, "SELECT start_date,end_date,status,previous_status FROM memberships WHERE id=$1 FOR UPDATE", id);
        using var lockedReader = locked.ExecuteReader();
        if (!lockedReader.Read()) throw new MissingRecordException("Абонемент не найден.");
        var endDate = lockedReader.GetFieldValue<DateOnly>(1);
        var currentStatus = lockedReader.GetString(2);
        var previousStatus = lockedReader.IsDBNull(3) ? null : lockedReader.GetString(3);
        lockedReader.Close();
        if (endDate < DateOnly.FromDateTime(ClubRules.Today))
            throw new DataConflictException("Нельзя восстановить абонемент после окончания срока действия.");
        if (currentStatus == MembershipStatuses.Active)
            throw new DataConflictException("Абонемент уже действует.");
        if (previousStatus is null && currentStatus == MembershipStatuses.Blocked)
            throw new DataConflictException("У абонемента нет состояния, которое можно восстановить.");
        using var cmd = Command(c, t, """
            UPDATE memberships SET status=CASE WHEN status='Frozen' THEN 'Active' ELSE coalesce(previous_status,'Active') END,previous_status=NULL
            WHERE id=$1 AND status IN ('Blocked','Frozen') AND NOT EXISTS (SELECT 1 FROM refunds WHERE membership_id=$1 GROUP BY membership_id HAVING sum(amount)>=memberships.price) RETURNING
            """ + " " + MemberColumns, id);
        var membership = One(cmd, Membership);
        if (membership != null) return membership;
        using var exists = Command(c, t, "SELECT 1 FROM memberships WHERE id=$1", id);
        if (exists.ExecuteScalar() == null) throw new MissingRecordException("Абонемент не найден.");
        throw new DataConflictException("Абонемент уже действует или полностью оплачен возвратом.");
    });
}
