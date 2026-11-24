using FitnessClub.Contracts;
using Npgsql;
using NpgsqlTypes;

namespace FitnessClub.Persistence;

public sealed class PostgresFitnessRepository(NpgsqlDataSource source) : IFitnessRepository
{
    private NpgsqlCommand Command(string sql, params object[] args)
    {
        var cmd = source.CreateCommand(sql);
        foreach (var arg in args) cmd.Parameters.AddWithValue(arg);
        return cmd;
    }
    private static CustomerDto Customer(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetDateTime(3));
    private static MembershipDto Membership(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetDateTime(3), r.GetDateTime(4), r.GetDecimal(5), r.GetString(6));
    private static VisitDto Visit(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetGuid(1), r.GetGuid(2), r.GetDateTime(3), r.GetString(4));
    private static DateTime Local(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Unspecified);
    private static void Date(NpgsqlCommand cmd, DateTime value) => cmd.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Date, Value = Local(value.Date) });

    public CustomerDto SaveCustomer(CustomerDto c, bool create)
    {
        using var cmd = Command(create
            ? "INSERT INTO customers(id, full_name, phone, birth_date) VALUES ($1,$2,$3,$4)"
            : "UPDATE customers SET full_name=$2, phone=$3, birth_date=$4 WHERE id=$1", c.Id, c.FullName, c.Phone);
        Date(cmd, c.BirthDate);
        if (cmd.ExecuteNonQuery() == 0) throw new DataConflictException("Клиент уже удалён.");
        return c;
    }
    public CustomerDto? GetCustomer(Guid id)
    {
        using var cmd = Command("SELECT id,full_name,phone,birth_date FROM customers WHERE id=$1", id);
        using var r = cmd.ExecuteReader();
        return r.Read() ? Customer(r) : null;
    }
    public IReadOnlyList<CustomerDto> SearchCustomers(string? query)
    {
        using var cmd = Command("""
            SELECT id,full_name,phone,birth_date FROM customers
            WHERE strpos(lower(full_name),lower($1)) > 0 OR strpos(lower(phone),lower($1)) > 0
            ORDER BY full_name,id
            """, query?.Trim() ?? "");
        using var r = cmd.ExecuteReader();
        var result = new List<CustomerDto>();
        while (r.Read()) result.Add(Customer(r));
        return result;
    }
    public bool DeleteCustomer(Guid id)
    {
        using var cmd = Command(
            "DELETE FROM customers WHERE id=$1", id);

        try
        {
            return cmd.ExecuteNonQuery() > 0;
        }
        catch (PostgresException ex)
            when (ex.SqlState is "23503" or "23001")
        {
            throw new DataConflictException(
                "Нельзя удалить клиента с абонементами или посещениями");
        }
    }
    public void AddMembership(MembershipDto m)
    {
        using var cmd = Command("INSERT INTO memberships(id,customer_id,type,start_date,end_date,price,status) VALUES ($1,$2,$3,$4,$5,$6,$7)", m.Id,m.CustomerId,m.Type);
        Date(cmd,m.StartDate); Date(cmd,m.EndDate);
        cmd.Parameters.AddWithValue(m.Price); cmd.Parameters.AddWithValue(m.Status);
        try { cmd.ExecuteNonQuery(); }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        { throw new DataConflictException("Клиент не существует или уже удалён."); }
    }
    public MembershipDto? GetMembership(Guid id)
    {
        using var cmd = Command("SELECT id,customer_id,type,start_date,end_date,price,status FROM memberships WHERE id=$1", id);
        using var r = cmd.ExecuteReader();
        return r.Read() ? Membership(r) : null;
    }
    public IReadOnlyList<MembershipDto> GetMemberships(Guid? customerId = null)
    {
        using var cmd = customerId.HasValue
            ? Command("SELECT id,customer_id,type,start_date,end_date,price,status FROM memberships WHERE customer_id=$1 ORDER BY start_date DESC,id", customerId.Value)
            : Command("SELECT id,customer_id,type,start_date,end_date,price,status FROM memberships ORDER BY start_date DESC,id");
        using var r = cmd.ExecuteReader();
        var result = new List<MembershipDto>();
        while (r.Read()) result.Add(Membership(r));
        return result;
    }
    public bool CancelMembership(Guid id)
    {
        using var cmd = Command("UPDATE memberships SET status='Blocked' WHERE id=$1", id);
        return cmd.ExecuteNonQuery() > 0;
    }
    public IReadOnlyList<VisitDto> GetVisits()
    {
        using var cmd = Command("SELECT id,customer_id,membership_id,visit_date,status FROM visits ORDER BY visit_date DESC,id");
        using var r = cmd.ExecuteReader();
        var result = new List<VisitDto>();
        while (r.Read()) result.Add(Visit(r));
        return result;
    }
    public async Task<RegisterVisitResult> AddVisitAsync(RegisterVisitRequest request, CancellationToken ct)
    {
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using var check = new NpgsqlCommand("SELECT id,customer_id,type,start_date,end_date,price,status FROM memberships WHERE id=$1 FOR UPDATE", connection, transaction);
        check.Parameters.AddWithValue(request.MembershipId);
        MembershipDto? m;
        await using (var r = await check.ExecuteReaderAsync(ct))
            m = await r.ReadAsync(ct) ? Membership(r) : null;
        if (m is null) return new(false, FitnessErrorCodes.MembershipNotFound);
        if (m.CustomerId != request.CustomerId) return new(false, FitnessErrorCodes.InvalidRequest);
        if (m.Status != MembershipStatuses.Active) return new(false, FitnessErrorCodes.MembershipBlocked);
        if (request.VisitDate.Date < m.StartDate.Date || request.VisitDate.Date > m.EndDate.Date)
            return new(false, FitnessErrorCodes.MembershipExpired);
        var visit = new VisitDto(Guid.NewGuid(), request.CustomerId, request.MembershipId, Local(request.VisitDate), VisitStatuses.Registered);
        await using var insert = new NpgsqlCommand("INSERT INTO visits(id,customer_id,membership_id,visit_date,status) VALUES ($1,$2,$3,$4,$5)", connection, transaction);
        insert.Parameters.AddWithValue(visit.Id);
        insert.Parameters.AddWithValue(visit.CustomerId);
        insert.Parameters.AddWithValue(visit.MembershipId);
        insert.Parameters.AddWithValue(NpgsqlDbType.Timestamp, visit.VisitDate);
        insert.Parameters.AddWithValue(visit.Status);
        try
        {
            await insert.ExecuteNonQueryAsync(ct);
            await transaction.CommitAsync(ct);
            return new(true, null, visit);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation && ex.ConstraintName == "ux_visits_customer_day")
        { return new(false, FitnessErrorCodes.DuplicateVisit); }
    }
}
