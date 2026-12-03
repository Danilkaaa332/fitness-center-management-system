ALTER TABLE customers ADD COLUMN archived_at timestamptz, ADD COLUMN status text NOT NULL DEFAULT 'Active'
    CHECK (status IN ('Active', 'Blocked'));

CREATE TABLE employees (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    login text NOT NULL CHECK (btrim(login) <> ''),
    role text NOT NULL CHECK (role IN ('Admin','Reception')),
    enabled boolean NOT NULL DEFAULT true,
    password_hash text NOT NULL,
    session_version integer NOT NULL DEFAULT 1
);
CREATE UNIQUE INDEX ux_employees_login ON employees(lower(login));

CREATE TABLE tariffs (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    name text NOT NULL CHECK (btrim(name) <> ''),
    duration_days integer NOT NULL CHECK (duration_days BETWEEN 1 AND 36500),
    price numeric(14,2) NOT NULL CHECK (price >= 0),
    active boolean NOT NULL DEFAULT true
);
CREATE UNIQUE INDEX ux_tariffs_name ON tariffs(lower(name));
INSERT INTO tariffs(name,duration_days,price) VALUES
    ('Разовое посещение',1,500), ('Месячный безлимит',30,3500),
    ('Квартальный',90,9000), ('Годовой с бассейном',365,24000);

-- Версия 001 не сохраняла дату продажи. Существующие строки остаются без даты.
ALTER TABLE memberships ADD COLUMN tariff_id uuid REFERENCES tariffs(id),
    ADD COLUMN request_id uuid UNIQUE, ADD COLUMN sold_at timestamptz,
    ADD COLUMN previous_status text CHECK (previous_status IN ('Active','Frozen'));
ALTER TABLE memberships ALTER COLUMN sold_at SET DEFAULT now();
CREATE INDEX ix_memberships_sold_at ON memberships(sold_at);
CREATE TABLE refunds (
    id uuid PRIMARY KEY,
    membership_id uuid NOT NULL REFERENCES memberships(id),
    amount numeric(14,2) NOT NULL CHECK (amount > 0),
    reason text NOT NULL CHECK (btrim(reason) <> ''),
    returned_at timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX ix_refunds_membership ON refunds(membership_id);
CREATE INDEX ix_refunds_returned_at ON refunds(returned_at);
DROP INDEX ux_visits_customer_day;
CREATE UNIQUE INDEX ux_visits_customer_day ON visits(customer_id,(visit_date::date))
    WHERE status='Registered';
CREATE INDEX ix_visits_date ON visits(visit_date) WHERE status='Registered';

CREATE TABLE audit_events (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    changed_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    actor_id uuid, actor_login text NOT NULL,
    entity text NOT NULL, entity_id uuid NOT NULL, action text NOT NULL,
    old_values jsonb, new_values jsonb
);
CREATE FUNCTION log_club_change() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE
    previous_row jsonb;
    current_row jsonb;
    staff_id uuid := nullif(current_setting('fitness.actor_id', true),'')::uuid;
    staff_login text := coalesce(nullif(current_setting('fitness.actor_login', true),''),'Система');
BEGIN
    IF TG_OP <> 'INSERT' THEN
        previous_row := to_jsonb(OLD) - ARRAY['password_hash','session_version','request_id'];
    END IF;
    IF TG_OP <> 'DELETE' THEN
        current_row := to_jsonb(NEW) - ARRAY['password_hash','session_version','request_id'];
    END IF;
    IF TG_OP='UPDATE' AND OLD IS NOT DISTINCT FROM NEW THEN RETURN NULL; END IF;
    INSERT INTO audit_events(actor_id,actor_login,entity,entity_id,action,old_values,new_values)
    VALUES(staff_id,staff_login,TG_TABLE_NAME,coalesce(current_row->>'id',previous_row->>'id')::uuid,
           TG_OP,previous_row,current_row);
    RETURN NULL;
END $$;
CREATE TRIGGER audit_customer AFTER INSERT OR UPDATE OR DELETE ON customers FOR EACH ROW EXECUTE FUNCTION log_club_change();
CREATE TRIGGER audit_membership AFTER INSERT OR UPDATE OR DELETE ON memberships FOR EACH ROW EXECUTE FUNCTION log_club_change();
CREATE TRIGGER audit_visit AFTER INSERT OR UPDATE OR DELETE ON visits FOR EACH ROW EXECUTE FUNCTION log_club_change();
CREATE TRIGGER audit_tariff AFTER INSERT OR UPDATE OR DELETE ON tariffs FOR EACH ROW EXECUTE FUNCTION log_club_change();
CREATE TRIGGER audit_employee AFTER INSERT OR UPDATE OR DELETE ON employees FOR EACH ROW EXECUTE FUNCTION log_club_change();
CREATE TRIGGER audit_refund AFTER INSERT OR UPDATE OR DELETE ON refunds FOR EACH ROW EXECUTE FUNCTION log_club_change();
