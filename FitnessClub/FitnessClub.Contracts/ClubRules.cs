using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FitnessClub.Contracts;

public static class ClubRules
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById(OperatingSystem.IsWindows() ? "Russian Standard Time" : "Europe/Moscow");
    public static DateTime ClubTime(DateTimeOffset value) => TimeZoneInfo.ConvertTime(value, Zone).DateTime;
    public static DateTime Today => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Zone).Date;

    public static DateTime EndDate(DateTime start, int days)
    {
        if (start == default) throw new ArgumentException("Укажите дату начала.");
        if (days < 1 || days - 1 > (DateTime.MaxValue.Date - start.Date).Days)
            throw new ArgumentOutOfRangeException(nameof(days), "Срок выходит за допустимые границы.");
        return start.Date.AddDays(days - 1);
    }

    public static bool Available(MembershipDto membership, DateTime date) =>
        membership.Status == MembershipStatuses.Active && IsWithinPeriod(membership, date);

    public static bool IsWithinPeriod(MembershipDto membership, DateTime date) =>
        date.Date >= membership.StartDate.Date && date.Date <= membership.EndDate.Date;

    public static string PhoneDigits(string input) => string.Concat(input.Where(char.IsAsciiDigit));

    public static void ValidatePhone(string phone)
    {
        if (string.IsNullOrWhiteSpace(phone))
            throw new ArgumentException("Укажите номер телефона.");
        var text = phone.Trim();
        if (text.StartsWith('+')) text = text[1..];
        if (text.Any(c => !char.IsAsciiDigit(c) && c is not (' ' or '(' or ')' or '-')) ||
            PhoneDigits(text).Length is < 7 or > 15)
            throw new ArgumentException("Введите телефон от 7 до 15 цифр. Допускаются пробелы, + в начале, скобки и дефисы.");
    }
}

public sealed class CalendarDateConverter : JsonConverter<DateTime>
{
    public override DateTime Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        var text = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
        if (text is null || text.Length < 10 ||
            !DateTime.TryParseExact(text[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date) ||
            (text.Length > 10 && (text[10] != 'T' || !reader.TryGetDateTimeOffset(out _))))
            throw new JsonException("Ожидается календарная дата в формате ГГГГ-ММ-ДД.");
        return date;
    }

    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
}

public sealed class VisitTimeConverter : JsonConverter<DateTime>
{
    public override DateTime Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String || !reader.TryGetDateTimeOffset(out var value))
            throw new JsonException("Ожидается дата посещения в формате ISO.");
        var text = reader.GetString()!;
        var timePart = text.Length > 10 ? text[10..] : "";
        return timePart.EndsWith("Z", StringComparison.OrdinalIgnoreCase) || timePart.Contains('+') || timePart.Contains('-')
            ? ClubRules.ClubTime(value) : value.DateTime;
    }
    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Kind == DateTimeKind.Unspecified ? value : ClubRules.ClubTime(new DateTimeOffset(value)));
}
