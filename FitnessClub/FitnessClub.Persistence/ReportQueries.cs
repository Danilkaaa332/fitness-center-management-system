using FitnessClub.Contracts;
using Npgsql;

namespace FitnessClub.Persistence;

public sealed partial class PostgresFitnessRepository
{
    public SummaryReportDto GetSummary(bool finance)
    {
        const string sql = """
            SELECT (SELECT count(*) FROM customers WHERE archived_at IS NULL),
                   (SELECT count(*) FROM memberships m JOIN customers c ON c.id=m.customer_id WHERE m.status='Active' AND c.status='Active' AND c.archived_at IS NULL AND $1 BETWEEN m.start_date AND m.end_date),
                   count(*), count(*) FILTER (WHERE visit_date >= $1 AND visit_date < $1 + 1),
                   CASE WHEN $2 THEN (SELECT coalesce(sum(price),0) FROM memberships)
                                      - (SELECT coalesce(sum(amount),0) FROM refunds) END,
                   (SELECT count(*) FROM workouts WHERE status='Completed' AND scheduled_at < ($1 + 1)::timestamp)
            FROM visits WHERE status='Registered' AND visit_date < $1 + 1
            """;
        return Find(sql, r => new SummaryReportDto(Count(r, 0), Count(r, 1), Count(r, 2), Count(r, 3),
            r.IsDBNull(4) ? null : r.GetDecimal(4), Count(r, 5)), DateOnly.FromDateTime(ClubRules.Today), finance)!;
    }

    public PeriodReportDto GetPeriod(DateOnly from, DateOnly to, bool finance)
    {
        if (from == default || to < from) throw new ArgumentException("Укажите период. Конечная дата должна быть не раньше начальной.");
        if (from > DateOnly.FromDateTime(ClubRules.Today) || to > DateOnly.FromDateTime(ClubRules.Today))
            throw new ArgumentOutOfRangeException(nameof(to), "Отчёт за будущие даты сформировать нельзя.");
        const string sql = """
            SELECT s.sales_count,
                (SELECT count(*) FROM visits WHERE status='Registered' AND visit_date >= $1::date AND visit_date < (least($2::date,$4::date)+1)),
                CASE WHEN $3 THEN s.total END, CASE WHEN $3 THEN f.total END,
                CASE WHEN $3 THEN s.total-f.total END,
                (SELECT count(*) FROM memberships WHERE sold_at IS NULL),
                (SELECT count(*) FROM workouts WHERE status='Completed'
                    AND scheduled_at >= $1::date::timestamp
                    AND scheduled_at < (least($2::date,$4::date)+1)::timestamp)
            FROM (SELECT count(*) AS sales_count,coalesce(sum(price),0) AS total FROM memberships
                  WHERE sold_at >= ($1::date::timestamp AT TIME ZONE 'Europe/Moscow')
                    AND sold_at < (($2::date+1)::timestamp AT TIME ZONE 'Europe/Moscow')) s
            CROSS JOIN (SELECT coalesce(sum(amount),0) AS total FROM refunds
                  WHERE returned_at >= ($1::date::timestamp AT TIME ZONE 'Europe/Moscow')
                    AND returned_at < (($2::date+1)::timestamp AT TIME ZONE 'Europe/Moscow')) f
            """;
        return Find(sql, r => new PeriodReportDto(Count(r, 0), Count(r, 1),
            r.IsDBNull(2) ? null : r.GetDecimal(2), r.IsDBNull(3) ? null : r.GetDecimal(3),
            r.IsDBNull(4) ? null : r.GetDecimal(4), Count(r, 5), Count(r, 6)), from, to, finance, DateOnly.FromDateTime(ClubRules.Today))!;
    }

    // PostgreSQL COUNT(*) возвращает bigint (int8), а DTO использует int.
    // Проверяем диапазон явно, чтобы отчёт не завершался InvalidCastException.
    private static int Count(NpgsqlDataReader reader, int ordinal) => checked((int)reader.GetInt64(ordinal));
}
