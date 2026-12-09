using FitnessClub.Contracts;
using Microsoft.Extensions.Logging;

namespace FitnessClub.WorkoutModule;

public class WorkoutService(ILogger<WorkoutService> logger, IFitnessRepository repository)
{
    public WorkoutDto Create(WorkoutRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.CustomerId == Guid.Empty)
            throw new ArgumentException("Укажите идентификатор клиента.", nameof(request));
        Validate(request, requireVersion: false);

        var workout = new WorkoutDto(
            Guid.NewGuid(),
            request.CustomerId,
            request.WorkoutType.Trim(),
            request.ScheduledAt,
            WorkoutStatuses.Scheduled,
            request.Notes?.Trim());

        var saved = repository.SaveWorkout(workout, create: true);
        logger.LogInformation(
            "Создана тренировка {WorkoutId} клиента {CustomerId}, тип {WorkoutType}, дата {ScheduledAt:yyyy-MM-dd HH:mm}.",
            saved.Id, saved.CustomerId, saved.WorkoutType, saved.ScheduledAt);
        return saved;
    }

    public WorkoutDto? Update(Guid id, WorkoutRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Validate(request, requireVersion: true);

        var existing = repository.GetWorkout(id);
        if (existing is null) return null;
        if (request.Version != existing.Version)
            throw new DataConflictException("Тренировка изменена другим сотрудником. Обновите данные.");
        if (existing.Status != WorkoutStatuses.Scheduled)
            throw new DataConflictException("Редактировать можно только запланированную тренировку.");

        var updated = existing with
        {
            CustomerId = request.CustomerId,
            WorkoutType = request.WorkoutType.Trim(),
            ScheduledAt = DateTime.SpecifyKind(request.ScheduledAt, DateTimeKind.Unspecified),
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
            Version = request.Version!.Value
        };

        var saved = repository.SaveWorkout(updated, create: false);
        logger.LogInformation("Обновлена тренировка {WorkoutId}.", id);
        return saved;
    }

    public WorkoutDto? GetById(Guid id) => repository.GetWorkout(id);

    public IReadOnlyList<WorkoutDto> Search(Guid? customerId = null) =>
        repository.GetWorkouts(customerId);

    public bool Complete(Guid id, long? version)
    {
        if (version is null or <= 0) throw new ArgumentException("Не указана версия тренировки. Обновите список.", nameof(version));
        var result = repository.SetWorkoutStatus(id, WorkoutStatuses.Completed, version);
        if (result) logger.LogInformation("Тренировка {WorkoutId} завершена.", id);
        return result;
    }

    public bool Cancel(Guid id, long? version)
    {
        if (version is null or <= 0) throw new ArgumentException("Не указана версия тренировки. Обновите список.", nameof(version));
        var result = repository.SetWorkoutStatus(id, WorkoutStatuses.Cancelled, version);
        if (result) logger.LogInformation("Тренировка {WorkoutId} отменена.", id);
        return result;
    }

    private static void Validate(WorkoutRequest request, bool requireVersion)
    {
        if (request.CustomerId == Guid.Empty)
            throw new ArgumentException("Укажите клиента тренировки.", nameof(request));
        if (string.IsNullOrWhiteSpace(request.WorkoutType) || request.WorkoutType.Trim().Length > 100)
            throw new ArgumentException("Вид тренировки должен содержать от 1 до 100 символов.", nameof(request));
        if (request.ScheduledAt == default || request.ScheduledAt.Year < 2000 || request.ScheduledAt.Year > 2200)
            throw new ArgumentException("Укажите корректные дату и время тренировки.", nameof(request));
        if (request.Notes?.Length > 1000)
            throw new ArgumentException("Примечание не должно превышать 1000 символов.", nameof(request));
        if (requireVersion && (request.Version is null or <= 0))
            throw new ArgumentException("Не указана версия тренировки. Обновите данные.", nameof(request));
    }
}
