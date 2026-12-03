using FitnessClub.Contracts;

namespace FitnessClub.Api;

public record ErrorDto(string Code, string Message);

public static class ErrorMessages
{
    public static string For(string? code) => code switch
    {
        FitnessErrorCodes.MembershipNotFound => "Абонемент не найден.",
        FitnessErrorCodes.MembershipBlocked => "Абонемент заблокирован или отменён.",
        FitnessErrorCodes.MembershipExpired => "Срок действия абонемента истёк или ещё не начался.",
        FitnessErrorCodes.DuplicateVisit => "Посещение на эту дату уже зарегистрировано.",
        FitnessErrorCodes.CustomerBlocked => "Клиент заблокирован.",
        FitnessErrorCodes.VisitBeforeBirth => "Дата посещения раньше даты рождения клиента.",
        FitnessErrorCodes.FutureVisit => "Нельзя отметить посещение на будущую дату.",
        _ => "Некорректный запрос."
    };
}
