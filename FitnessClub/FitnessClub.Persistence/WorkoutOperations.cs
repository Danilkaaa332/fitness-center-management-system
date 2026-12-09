using FitnessClub.Contracts;
using Npgsql;

namespace FitnessClub.Persistence;

public sealed partial class PostgresFitnessRepository
{
    private const string WorkoutColumns = "id,customer_id,workout_type,scheduled_at,status,notes,version";

    private static WorkoutDto Workout(NpgsqlDataReader r) =>
        new(r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetDateTime(3), r.GetString(4),
            r.IsDBNull(5) ? null : r.GetString(5), r.GetInt64(6));

    public WorkoutDto SaveWorkout(WorkoutDto workout, bool create) => Write((connection, tx) =>
    {
        if (create)
        {
            // Блокировка строки клиента защищает от одновременного архивирования/блокировки.
            EnsureWorkoutCustomerCanBeScheduled(connection, tx, workout.CustomerId, workout.ScheduledAt);

            using var insert = Command(connection, tx,
                "INSERT INTO workouts(id,customer_id,workout_type,scheduled_at,status,notes) " +
                "VALUES ($1,$2,$3,$4,'Scheduled',$5) RETURNING " + WorkoutColumns,
                workout.Id, workout.CustomerId, workout.WorkoutType.Trim(),
                DateTime.SpecifyKind(workout.ScheduledAt, DateTimeKind.Unspecified),
                workout.Notes is null ? (object)DBNull.Value : workout.Notes.Trim());
            return One(insert, Workout)!;
        }

        // Обновление
        using var lockRow = Command(connection, tx,
            "SELECT " + WorkoutColumns + " FROM workouts WHERE id=$1 FOR UPDATE", workout.Id);
        var current = One(lockRow, Workout) ?? throw new MissingRecordException("Тренировка не найдена.");
        if (current.Status != WorkoutStatuses.Scheduled)
            throw new DataConflictException("Редактировать можно только запланированную тренировку.");
        if (workout.Version <= 0 || workout.Version != current.Version)
            throw new DataConflictException("Тренировка изменена другим сотрудником. Обновите данные.");
        EnsureWorkoutCustomerCanBeScheduled(connection, tx, workout.CustomerId, workout.ScheduledAt);

        using var update = Command(connection, tx,
            "UPDATE workouts SET customer_id=$2,workout_type=$3,scheduled_at=$4,notes=$5 WHERE id=$1 RETURNING " + WorkoutColumns,
            workout.Id, workout.CustomerId, workout.WorkoutType.Trim(),
            DateTime.SpecifyKind(workout.ScheduledAt, DateTimeKind.Unspecified),
            workout.Notes is null ? (object)DBNull.Value : workout.Notes.Trim());
        return One(update, Workout)!;
    });

    public WorkoutDto? GetWorkout(Guid id) =>
        Find("SELECT " + WorkoutColumns + " FROM workouts WHERE id=$1", Workout, id);

    public IReadOnlyList<WorkoutDto> GetWorkouts(Guid? customerId = null)
    {
        var sql = customerId.HasValue
            ? "SELECT " + WorkoutColumns + " FROM workouts WHERE customer_id=$1 ORDER BY scheduled_at DESC"
            : "SELECT " + WorkoutColumns + " FROM workouts ORDER BY scheduled_at DESC";
        return customerId.HasValue
            ? List(sql, Workout, customerId.Value)
            : List(sql, Workout);
    }

    public bool SetWorkoutStatus(Guid id, string status, long? version) => Write((connection, tx) =>
    {
        if (status is not (WorkoutStatuses.Scheduled or WorkoutStatuses.Completed or WorkoutStatuses.Cancelled))
            throw new ArgumentException("Недопустимый статус тренировки.", nameof(status));

        using var lockRow = Command(connection, tx,
            "SELECT " + WorkoutColumns + " FROM workouts WHERE id=$1 FOR UPDATE", id);
        var current = One(lockRow, Workout) ?? throw new MissingRecordException("Тренировка не найдена.");
        if (version is null or <= 0 || version != current.Version)
            throw new DataConflictException("Тренировка изменена другим сотрудником. Обновите данные.");
        if (current.Status != WorkoutStatuses.Scheduled)
            throw new DataConflictException("Завершённую или отменённую тренировку нельзя изменить повторно.");

        using var cmd = Command(connection, tx,
            "UPDATE workouts SET status=$2 WHERE id=$1", id, status);
        return cmd.ExecuteNonQuery() == 1;
    });

    private static void EnsureWorkoutCustomerCanBeScheduled(
        NpgsqlConnection connection,
        NpgsqlTransaction tx,
        Guid customerId,
        DateTime scheduledAt)
    {
        using var check = Command(connection, tx,
            "SELECT status FROM customers WHERE id=$1 AND archived_at IS NULL FOR UPDATE", customerId);
        var status = check.ExecuteScalar() as string;
        if (status is null) throw new MissingRecordException("Клиент не найден или находится в архиве.");
        if (status != CustomerStatuses.Active)
            throw new DataConflictException("Нельзя назначить тренировку заблокированному клиенту.");

        // Абонемент должен принадлежать этому клиенту, иметь Active-статус
        // и покрывать календарную дату тренировки (обе границы включительны).
        // Строка клиента уже заблокирована FOR UPDATE; миграция 008 использует
        // ту же блокировку при продаже/изменении абонемента.
        using var membership = Command(connection, tx,
            "SELECT id FROM memberships " +
            "WHERE customer_id=$1 AND status='Active' " +
            "AND start_date <= $2::date AND end_date >= $2::date " +
            "ORDER BY start_date DESC LIMIT 1",
            customerId,
            DateTime.SpecifyKind(scheduledAt.Date, DateTimeKind.Unspecified));
        if (membership.ExecuteScalar() is null)
            throw new WorkoutMembershipRequiredException(
                "Для записи на тренировку необходим действующий абонемент клиента, срок которого включает дату тренировки.");
    }
}
