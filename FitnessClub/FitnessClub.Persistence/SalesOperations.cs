using FitnessClub.Contracts;
using Npgsql;

namespace FitnessClub.Persistence;

public sealed partial class PostgresFitnessRepository
{
    private const string TariffColumns = "id,name,duration_days,price,active,version";
    private static TariffDto Tariff(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetString(1), r.GetInt32(2), r.GetDecimal(3), r.GetBoolean(4), r.GetInt64(5));

    public List<TariffDto> GetTariffs() => List("SELECT " + TariffColumns + " FROM tariffs ORDER BY duration_days,name", Tariff);
    public TariffDto? GetTariff(Guid id) => Find("SELECT " + TariffColumns + " FROM tariffs WHERE id=$1", Tariff, id);

    public TariffDto SaveTariff(Guid? id, TariffRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Trim().Length > 120)
            throw new ArgumentException("Название тарифа должно содержать от 1 до 120 символов.");
        if (request.DurationDays is < 1 or > 36500)
            throw new ArgumentException("Укажите срок от 1 до 36 500 дней.");
        ValidateAmount(request.Price);
        try
        {
            return Write((c, t) =>
            {
                if (id is Guid existingId)
                {
                    using var existing = Command(c, t, "SELECT " + TariffColumns + " FROM tariffs WHERE id=$1 FOR UPDATE", existingId);
                    var old = One(existing, Tariff) ?? throw new MissingRecordException("Тариф не найден.");
                    if (request.Version != old.Version) throw new DataConflictException("Тариф изменён другим сотрудником. Обновите данные.");
                }
                var sql = id.HasValue ? "UPDATE tariffs SET name=$2,duration_days=$3,price=$4,active=$5 WHERE id=$1"
                    : "INSERT INTO tariffs(id,name,duration_days,price,active) VALUES ($1,$2,$3,$4,$5)";
                using var cmd = Command(c, t, sql + " RETURNING " + TariffColumns, id ?? Guid.NewGuid(),
                    request.Name.Trim(), request.DurationDays, request.Price, request.Active);
                return One(cmd, Tariff) ?? throw new MissingRecordException("Тариф не найден.");
            });
        }
        catch (PostgresException ex) when (ex.ConstraintName == "ux_tariffs_name")
        { throw new DataConflictException("Тариф с таким названием уже есть."); }
    }

    private static void ValidateAmount(decimal amount)
    {
        if (amount < 0 || amount > 999999999999.99m || decimal.Round(amount, 2) != amount)
            throw new ArgumentException("Укажите сумму в рублях с точностью до копеек.");
    }

    private static void LockRequest(NpgsqlConnection c, NpgsqlTransaction t, Guid id)
    {
        using var cmd = Command(c, t, "SELECT pg_advisory_xact_lock(hashtextextended($1,0))", id.ToString());
        cmd.ExecuteNonQuery();
    }

    public (MembershipDto Membership, bool Created) SellMembership(SellMembershipRequest request)
    {
        if (request.RequestId == Guid.Empty || request.CustomerId == Guid.Empty || request.TariffId == Guid.Empty || request.StartDate == default)
            throw new ArgumentException("Укажите клиента, тариф, дату начала и идентификатор операции.");
        return Write((c, t) =>
        {
            LockRequest(c, t, request.RequestId);
            using var prior = Command(c, t, "SELECT " + MemberColumns + ",tariff_id FROM memberships WHERE request_id=$1", request.RequestId);
            using (var r = prior.ExecuteReader())
            {
                if (r.Read())
                {
                    var existing = Membership(r);
                    if (existing.CustomerId != request.CustomerId || existing.StartDate.Date != request.StartDate.Date || r.GetGuid(7) != request.TariffId)
                        throw new DataConflictException("Этот идентификатор уже использован для другой продажи.");
                    return (existing, false);
                }
            }
            EnsureCustomerActive(c, t, request.CustomerId, request.StartDate);
            using var lookup = Command(c, t, "SELECT " + TariffColumns + " FROM tariffs WHERE id=$1 FOR SHARE", request.TariffId);
            var tariff = One(lookup, Tariff) ?? throw new MissingRecordException("Тариф не найден.");
            if (!tariff.Active) throw new DataConflictException("Тариф закрыт для продаж.");
            if (request.ExpectedPrice != tariff.Price || request.ExpectedDays != tariff.DurationDays || request.ExpectedName != tariff.Name)
                throw new DataConflictException("Условия тарифа изменились или не подтверждены. Обновите данные и подтвердите новую цену и срок.");
            var end = ClubRules.EndDate(request.StartDate, tariff.DurationDays);
            using var sale = Command(c, t, """
                INSERT INTO memberships(id,customer_id,type,start_date,end_date,price,status,tariff_id,request_id)
                VALUES ($1,$2,$3,$4,$5,$6,'Active',$7,$8) RETURNING
                """ + " " + MemberColumns, Guid.NewGuid(), request.CustomerId, tariff.Name, DateOnly.FromDateTime(request.StartDate),
                DateOnly.FromDateTime(end), tariff.Price, tariff.Id, request.RequestId);
            return (One(sale, Membership)!, true);
        });
    }

    public void RecordRefund(Guid membershipId, RefundRequest request)
    {
        ValidateAmount(request.Amount);
        if (request.RequestId == Guid.Empty || request.Amount <= 0 || string.IsNullOrWhiteSpace(request.Reason))
            throw new ArgumentException("Укажите идентификатор операции, положительную сумму и причину возврата.");
        Write((c, t) =>
        {
            LockRequest(c, t, request.RequestId);
            using var prior = Command(c, t, "SELECT membership_id,amount,reason FROM refunds WHERE id=$1", request.RequestId);
            using (var r = prior.ExecuteReader())
            {
                if (r.Read())
                {
                    if (r.GetGuid(0) != membershipId || r.GetDecimal(1) != request.Amount || r.GetString(2) != request.Reason.Trim())
                        throw new DataConflictException("Идентификатор возврата уже использован.");
                    return 0;
                }
            }
            using var price = Command(c, t, "SELECT price FROM memberships WHERE id=$1 FOR UPDATE", membershipId);
            var paid = price.ExecuteScalar() as decimal? ?? throw new MissingRecordException("Абонемент не найден.");
            using var total = Command(c, t, "SELECT coalesce(sum(amount),0) FROM refunds WHERE membership_id=$1", membershipId);
            var refunded = (decimal)total.ExecuteScalar()!;
            if (request.Amount > paid - refunded)
                throw new DataConflictException("Сумма возврата превышает оставшуюся оплату.");
            using var cmd = Command(c, t, "INSERT INTO refunds(id,membership_id,amount,reason) VALUES ($1,$2,$3,$4)",
                request.RequestId, membershipId, request.Amount, request.Reason.Trim());
            var changed = cmd.ExecuteNonQuery();
            if (refunded + request.Amount == paid)
            {
                using var cancel = Command(c, t, "UPDATE memberships SET previous_status=NULL,status='Blocked' WHERE id=$1", membershipId);
                cancel.ExecuteNonQuery();
            }
            return changed;
        });
    }
}
