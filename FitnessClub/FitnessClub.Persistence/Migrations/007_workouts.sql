-- Модуль учёта тренировок (issue #1)
CREATE TABLE workouts (
    id uuid PRIMARY KEY,
    customer_id uuid NOT NULL REFERENCES customers(id) ON DELETE RESTRICT,
    workout_type text NOT NULL CHECK (length(btrim(workout_type)) > 0),
    scheduled_at timestamp without time zone NOT NULL,
    status text NOT NULL CHECK (status IN ('Scheduled', 'Completed', 'Cancelled')) DEFAULT 'Scheduled',
    notes text,
    version bigint NOT NULL DEFAULT 1
);
CREATE INDEX ix_workouts_customer ON workouts(customer_id);
CREATE INDEX ix_workouts_scheduled_at ON workouts(scheduled_at);
CREATE TRIGGER version_workout BEFORE UPDATE ON workouts FOR EACH ROW EXECUTE FUNCTION bump_customer_version();
-- Включаем журналирование изменений тренировок
CREATE TRIGGER audit_workout AFTER INSERT OR UPDATE OR DELETE ON workouts FOR EACH ROW EXECUTE FUNCTION log_club_change();
