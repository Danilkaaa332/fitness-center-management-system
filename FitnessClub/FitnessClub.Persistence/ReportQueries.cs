using FitnessClub.Contracts;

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
                                      - (SELECT coalesce(sum(amount),0) FROM refunds) END
            FROM visits WHERE status='Registered' AND visit_date < $1 + 1
            """;
        return Find(sql, r => new SummaryReportDto(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3),
            r.IsDBNull(4) ? null : r.GetDecimal(4)), DateOnly.FromDateTime(ClubRules.Today), finance)!;
    }

    public PeriodReportDto GetPeriod(DateOnly from, DateOnly to, bool finance)
    {
        if (from == default || to < from) throw new ArgumentException("Укажите период. Конечная дата должна быть не раньше начальной.");
        const string sql = """
            SELECT s.sales_count,
                (SELECT count(*) FROM visits WHERE status='Registered' AND visit_date >= $1::date AND visit_date < (least($2::date,$4::date)+1)),
                CASE WHEN $3 THEN s.total END, CASE WHEN $3 THEN f.total END,
                CASE WHEN $3 THEN s.total-f.total END,
                (SELECT count(*) FROM memberships WHERE sold_at IS NULL)
            FROM (SELECT count(*) AS sales_count,coalesce(sum(price),0) AS total FROM memberships
                  WHERE sold_at >= ($1::date::timestamp AT TIME ZONE 'Europe/Moscow')
                    AND sold_at < (($2::date+1)::timestamp AT TIME ZONE 'Europe/Moscow')) s
            CROSS JOIN (SELECT coalesce(sum(amount),0) AS total FROM refunds
                  WHERE returned_at >= ($1::date::timestamp AT TIME ZONE 'Europe/Moscow')
                    AND returned_at < (($2::date+1)::timestamp AT TIME ZONE 'Europe/Moscow')) f
            """;
        return Find(sql, r => new PeriodReportDto(r.GetInt32(0), r.GetInt32(1),
            r.IsDBNull(2) ? null : r.GetDecimal(2), r.IsDBNull(3) ? null : r.GetDecimal(3),
            r.IsDBNull(4) ? null : r.GetDecimal(4), r.GetInt32(5)), from, to, finance, DateOnly.FromDateTime(ClubRules.Today))!;
    }
}
