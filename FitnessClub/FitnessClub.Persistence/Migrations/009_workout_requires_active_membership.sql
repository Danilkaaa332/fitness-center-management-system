

CREATE OR REPLACE FUNCTION guard_workout_active_membership()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN

    IF TG_OP = 'UPDATE'
       AND NEW.status <> 'Scheduled'
       AND NEW.customer_id = OLD.customer_id
       AND NEW.scheduled_at = OLD.scheduled_at THEN
        RETURN NEW;
    END IF;

    PERFORM 1
    FROM customers
    WHERE id = NEW.customer_id
      AND archived_at IS NULL
      AND status = 'Active'
    FOR UPDATE;

    IF NOT FOUND THEN
        RAISE EXCEPTION 'Для записи на тренировку требуется активная карточка клиента.'
            USING ERRCODE = '23514', CONSTRAINT = 'ck_workouts_active_customer';
    END IF;

    PERFORM 1
    FROM memberships
    WHERE customer_id = NEW.customer_id
      AND status = 'Active'
      AND start_date <= NEW.scheduled_at::date
      AND end_date >= NEW.scheduled_at::date
    LIMIT 1;

    IF NOT FOUND THEN
        RAISE EXCEPTION 'Для записи на тренировку необходим действующий абонемент клиента, срок которого включает дату тренировки.'
            USING ERRCODE = '23514', CONSTRAINT = 'ck_workouts_active_membership';
    END IF;

    RETURN NEW;
END;
$$;

CREATE TRIGGER workout_requires_active_membership
BEFORE INSERT OR UPDATE OF customer_id, scheduled_at, status ON workouts
FOR EACH ROW EXECUTE FUNCTION guard_workout_active_membership();
