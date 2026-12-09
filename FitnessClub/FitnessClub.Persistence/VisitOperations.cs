using FitnessClub.Contracts;
using Npgsql;

namespace FitnessClub.Persistence;

public sealed partial class PostgresFitnessRepository
{
    public Task<RegisterVisitResult> AddVisitAsync(RegisterVisitRequest request, CancellationToken ct) =>
        SaveVisitAsync(null, request, ct);

    public async Task<RegisterVisitResult> SaveVisitAsync(Guid? visitId, RegisterVisitRequest request, CancellationToken ct)
    {
        if (request.CustomerId == Guid.Empty || request.MembershipId == Guid.Empty || request.VisitDate == default)
            return new(false, FitnessErrorCodes.InvalidRequest);
        if (request.VisitDate.Date > ClubRules.Today) return new(false, FitnessErrorCodes.FutureVisit);
        await using var c = await source.OpenConnectionAsync(ct);
        await using var t = await c.BeginTransactionAsync(ct);
        using var actor = ActorCommand(c, t);
        await actor.ExecuteNonQueryAsync(ct);
        if (visitId is Guid id)
        {
            using var existing = Command(c, t, "SELECT " + VisitColumns + " FROM visits WHERE id=$1 FOR UPDATE", id);
            VisitDto old;
            await using (var reader = await existing.ExecuteReaderAsync(ct))
                old = await reader.ReadAsync(ct) ? Visit(reader) : throw new MissingRecordException("Посещение не найдено.");
            if (request.Version != old.Version) throw new DataConflictException("Посещение изменено другим сотрудником. Обновите данные.");
            if (old.Status != VisitStatuses.Registered) throw new DataConflictException("Отменённую отметку нельзя изменить.");
        }

        using var customer = Command(c, t, "SELECT " + CustomerColumns + " FROM customers WHERE id=$1 AND archived_at IS NULL FOR SHARE", request.CustomerId);
        CustomerDto? client;
        await using (var r = await customer.ExecuteReaderAsync(ct)) client = await r.ReadAsync(ct) ? Customer(r) : null;
        if (client is null) throw new MissingRecordException("Клиент не найден.");
        if (client.Status != CustomerStatuses.Active) return new(false, FitnessErrorCodes.CustomerBlocked);
        if (request.VisitDate.Date < client.BirthDate.Date) return new(false, FitnessErrorCodes.VisitBeforeBirth);

        using var check = Command(c, t, "SELECT " + MemberColumns + " FROM memberships WHERE id=$1 FOR SHARE", request.MembershipId);
        MembershipDto? member;
        await using (var r = await check.ExecuteReaderAsync(ct)) member = await r.ReadAsync(ct) ? Membership(r) : null;
        if (member is null) return new(false, FitnessErrorCodes.MembershipNotFound);
        if (member.CustomerId != request.CustomerId) return new(false, FitnessErrorCodes.InvalidRequest);
        if (member.Status != MembershipStatuses.Active) return new(false, FitnessErrorCodes.MembershipBlocked);
        if (!ClubRules.IsWithinPeriod(member, request.VisitDate)) return new(false, FitnessErrorCodes.MembershipExpired);

        var visit = new VisitDto(visitId ?? Guid.NewGuid(), request.CustomerId, request.MembershipId,
            DateTime.SpecifyKind(request.VisitDate, DateTimeKind.Unspecified), VisitStatuses.Registered);
        var sql = visitId.HasValue
            ? "UPDATE visits SET customer_id=$2,membership_id=$3,visit_date=$4 WHERE id=$1"
            : "INSERT INTO visits(id,customer_id,membership_id,visit_date,status) VALUES ($1,$2,$3,$4,'Registered')";
        using var save = Command(c, t, sql + " RETURNING " + VisitColumns, visit.Id, visit.CustomerId, visit.MembershipId, visit.VisitDate);
        try
        {
            await using (var reader = await save.ExecuteReaderAsync(ct))
                visit = await reader.ReadAsync(ct) ? Visit(reader) : throw new MissingRecordException("Посещение не найдено.");
            await t.CommitAsync(ct);
            return new(true, null, visit);
        }
        catch (PostgresException ex) when (ex.ConstraintName == "ux_visits_customer_day")
        { return new(false, FitnessErrorCodes.DuplicateVisit); }
    }

    public bool CancelVisit(Guid id, long? version) => Write((c, t) =>
    {
        using var read = Command(c, t, "SELECT " + VisitColumns + " FROM visits WHERE id=$1 FOR UPDATE", id);
        var current = One(read, Visit) ?? throw new MissingRecordException("Посещение не найдено.");
        if (version is null or <= 0 || version != current.Version)
            throw new DataConflictException("Посещение изменено другим сотрудником. Обновите список и повторите отмену.");
        if (current.Status != VisitStatuses.Registered)
            throw new DataConflictException("Посещение уже отменено. Повторная отмена не требуется.");
        using var cmd = Command(c, t, "UPDATE visits SET status='Cancelled' WHERE id=$1 AND status='Registered'", id);
        if (cmd.ExecuteNonQuery() != 1)
            throw new DataConflictException("Состояние посещения изменилось. Обновите список.");
        return true;
    });
}
