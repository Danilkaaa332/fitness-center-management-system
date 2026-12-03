using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace FitnessClub.Desktop.Converters;

public class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) =>
        value is true ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

public class ErrorToBrushConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) =>
        new SolidColorBrush(value is true ? Color.FromRgb(0xC9, 0x2A, 0x2A) : Color.FromRgb(0x2B, 0x8A, 0x3E));
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

public class StatusToBrushConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) => (value as string) switch
    {
        "Активен" or "Отмечено" => new SolidColorBrush(Color.FromRgb(0x2B, 0x8A, 0x3E)),
        "Истёк" or "Отменён" or "Отменено" => new SolidColorBrush(Color.FromRgb(0xC9, 0x2A, 0x2A)),
        _ => new SolidColorBrush(Color.FromRgb(0x66, 0x70, 0x85)),
    };
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}


public class AuditLabelConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) => (value as string) switch
    {
        "PASSWORD_CHANGE" => "Смена пароля",
        "INSERT" => "Добавление",
        "UPDATE" => "Изменение",
        "DELETE" => "Удаление",
        "customers" => "Клиенты",
        "memberships" => "Абонементы",
        "visits" => "Посещения",
        "tariffs" => "Тарифы",
        "employees" => "Сотрудники",
        "refunds" => "Возвраты",
        _ => value ?? string.Empty
    };
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}
