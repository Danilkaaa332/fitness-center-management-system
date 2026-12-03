-- Локальная идентичность базы не переносится в снимках.
CREATE TABLE club_instance (singleton boolean PRIMARY KEY DEFAULT true CHECK (singleton), id uuid NOT NULL DEFAULT gen_random_uuid(), initial_login_shown boolean NOT NULL DEFAULT false);
INSERT INTO club_instance(initial_login_shown) SELECT EXISTS(SELECT 1 FROM employees);
ALTER TABLE customers ADD COLUMN version bigint NOT NULL DEFAULT 1;
CREATE TABLE customer_requests (id uuid PRIMARY KEY, customer_id uuid NOT NULL REFERENCES customers(id), full_name text NOT NULL, phone text NOT NULL, birth_date date NOT NULL);
CREATE FUNCTION bump_customer_version() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF OLD IS DISTINCT FROM NEW THEN NEW.version := OLD.version + 1; END IF;
    RETURN NEW;
END $$;
CREATE TRIGGER version_customer BEFORE UPDATE ON customers FOR EACH ROW EXECUTE FUNCTION bump_customer_version();
CREATE OR REPLACE FUNCTION log_club_change() RETURNS trigger LANGUAGE plpgsql AS $$
DECLARE
    previous_row jsonb;
    current_row jsonb;
    staff_id uuid := nullif(current_setting('fitness.actor_id', true),'')::uuid;
    staff_login text := coalesce(nullif(current_setting('fitness.actor_login', true),''),'Система');
BEGIN
    IF TG_OP <> 'INSERT' THEN previous_row := to_jsonb(OLD) - ARRAY['password_hash','session_version','request_id','version']; END IF;
    IF TG_OP <> 'DELETE' THEN current_row := to_jsonb(NEW) - ARRAY['password_hash','session_version','request_id','version']; END IF;
    IF TG_OP='UPDATE' THEN
        IF TG_TABLE_NAME='employees' THEN
            IF (to_jsonb(OLD)->>'password_hash') IS DISTINCT FROM (to_jsonb(NEW)->>'password_hash') THEN
                INSERT INTO audit_events(actor_id,actor_login,entity,entity_id,action,old_values,new_values)
                VALUES(staff_id,staff_login,TG_TABLE_NAME,NEW.id,'PASSWORD_CHANGE',NULL,jsonb_build_object('login',NEW.login));
            END IF;
        END IF;
        IF previous_row IS NOT DISTINCT FROM current_row THEN RETURN NULL; END IF;
    END IF;
    INSERT INTO audit_events(actor_id,actor_login,entity,entity_id,action,old_values,new_values)
    VALUES(staff_id,staff_login,TG_TABLE_NAME,coalesce(current_row->>'id',previous_row->>'id')::uuid,TG_OP,previous_row,current_row);
    RETURN NULL;
END $$;
