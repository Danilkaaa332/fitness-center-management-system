-- Optimistic concurrency for administrative forms and visit corrections.
ALTER TABLE tariffs ADD COLUMN version bigint NOT NULL DEFAULT 1;
ALTER TABLE employees ADD COLUMN version bigint NOT NULL DEFAULT 1;
ALTER TABLE visits ADD COLUMN version bigint NOT NULL DEFAULT 1;
CREATE TRIGGER version_tariff BEFORE UPDATE ON tariffs FOR EACH ROW EXECUTE FUNCTION bump_customer_version();
CREATE TRIGGER version_employee BEFORE UPDATE ON employees FOR EACH ROW EXECUTE FUNCTION bump_customer_version();
CREATE TRIGGER version_visit BEFORE UPDATE ON visits FOR EACH ROW EXECUTE FUNCTION bump_customer_version();

-- Полный возврат прекращает право на посещение, не меняя историю оплаты.
UPDATE memberships m SET status='Blocked', previous_status=NULL
WHERE status <> 'Blocked' AND EXISTS (SELECT 1 FROM refunds r WHERE r.membership_id=m.id GROUP BY r.membership_id HAVING sum(r.amount)>=m.price);
