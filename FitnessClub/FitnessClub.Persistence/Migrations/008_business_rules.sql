-- Правила предметной области, которые должны соблюдаться и при прямом обращении к API/БД.

-- Нормализация номера: форматирование игнорируется, российский префикс 8 приводится к 7.
CREATE OR REPLACE FUNCTION fitness_normalize_phone(value text)
RETURNS text
LANGUAGE sql
IMMUTABLE
PARALLEL SAFE
AS $$
    SELECT CASE
        WHEN length(digits) = 11 AND left(digits, 1) = '8' THEN '7' || substr(digits, 2)
        ELSE digits
    END
    FROM (SELECT regexp_replace(coalesce(value, ''), '[^0-9]', '', 'g') AS digits) normalized;
$$;

-- Активные карточки не могут иметь один и тот же нормализованный телефон.
-- Advisory lock сериализует одновременные операции создания/изменения/восстановления.
CREATE OR REPLACE FUNCTION guard_customer_phone_duplicate()
RETURNS trigger
LANGUAGE plpgsql
AS $$
DECLARE
    normalized text;
BEGIN
    IF NEW.archived_at IS NOT NULL THEN
        RETURN NEW;
    END IF;

    normalized := fitness_normalize_phone(NEW.phone);
    IF normalized = '' THEN
        RETURN NEW;
    END IF;

    PERFORM pg_advisory_xact_lock(hashtextextended('fitness-customer-phone:' || normalized, 0));

    IF EXISTS (
        SELECT 1
        FROM customers c
        WHERE c.id <> NEW.id
          AND c.archived_at IS NULL
          AND fitness_normalize_phone(c.phone) = normalized
    ) THEN
        RAISE EXCEPTION 'Клиент с таким номером телефона уже существует.'
            USING ERRCODE = '23505', CONSTRAINT = 'ux_customers_normalized_phone';
    END IF;

    RETURN NEW;
END;
$$;

-- Не скрываем уже существующие конфликты при обновлении старой базы.
-- Миграция завершится понятной ошибкой до включения новых правил; записи нужно
-- вручную сверить и объединить/исправить, не удаляя историю клиентов.
DO $$
BEGIN
    IF EXISTS (
        SELECT fitness_normalize_phone(phone)
        FROM customers
        WHERE archived_at IS NULL AND fitness_normalize_phone(phone) <> ''
        GROUP BY fitness_normalize_phone(phone)
        HAVING count(*) > 1
    ) THEN
        RAISE EXCEPTION 'Обнаружены дубликаты нормализованных телефонов активных карточек клиентов. Объедините или исправьте карточки и повторите миграцию 008.'
            USING ERRCODE = '23505', CONSTRAINT = 'ux_customers_normalized_phone';
    END IF;
END;
$$;

CREATE UNIQUE INDEX ux_customers_normalized_phone
    ON customers (fitness_normalize_phone(phone))
    WHERE archived_at IS NULL AND fitness_normalize_phone(phone) <> '';

CREATE TRIGGER customer_phone_duplicate_guard
BEFORE INSERT OR UPDATE OF phone, archived_at ON customers
FOR EACH ROW EXECUTE FUNCTION guard_customer_phone_duplicate();

-- Бизнес-правило: периоды абонементов со статусом Active/Frozen одного клиента
-- не должны пересекаться. Даты считаются включительно. Блокированные записи
-- (отмена/полный возврат) не блокируют новый период.
CREATE OR REPLACE FUNCTION guard_membership_period_overlap()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    IF NEW.status IN ('Active', 'Frozen') THEN
        -- Блокировка строки клиента защищает от параллельной продажи второго абонемента.
        PERFORM 1 FROM customers WHERE id = NEW.customer_id FOR UPDATE;

        IF EXISTS (
            SELECT 1
            FROM memberships m
            WHERE m.customer_id = NEW.customer_id
              AND m.id <> NEW.id
              AND m.status IN ('Active', 'Frozen')
              AND m.start_date <= NEW.end_date
              AND m.end_date >= NEW.start_date
        ) THEN
            RAISE EXCEPTION 'Срок действия абонемента пересекается с другим действующим или замороженным абонементом клиента.'
                USING ERRCODE = '23505', CONSTRAINT = 'ex_membership_active_period';
        END IF;
    END IF;

    RETURN NEW;
END;
$$;

DO $$
BEGIN
    IF EXISTS (
        SELECT 1
        FROM memberships a
        JOIN memberships b ON b.customer_id = a.customer_id AND b.id > a.id
        WHERE a.status IN ('Active', 'Frozen')
          AND b.status IN ('Active', 'Frozen')
          AND a.start_date <= b.end_date
          AND a.end_date >= b.start_date
    ) THEN
        RAISE EXCEPTION 'Обнаружены пересекающиеся периоды Active/Frozen абонементов. Исправьте существующие периоды и повторите миграцию 008.'
            USING ERRCODE = '23505', CONSTRAINT = 'ex_membership_active_period';
    END IF;
END;
$$;

CREATE TRIGGER membership_period_overlap_guard
BEFORE INSERT OR UPDATE OF customer_id, start_date, end_date, status ON memberships
FOR EACH ROW EXECUTE FUNCTION guard_membership_period_overlap();

-- В новой модели тренировки имеют ограниченный размер полей.
ALTER TABLE workouts
    ADD CONSTRAINT ck_workouts_type_length CHECK (length(btrim(workout_type)) BETWEEN 1 AND 100),
    ADD CONSTRAINT ck_workouts_notes_length CHECK (notes IS NULL OR length(notes) <= 1000);
