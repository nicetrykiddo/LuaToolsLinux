using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace LuaToolsGui;

public class ImagePathToSourceConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string s || string.IsNullOrWhiteSpace(s)) return null;
        try
        {
            return new Bitmap(s);
        }
        catch
        {
            return null;
        }
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public class InverseBoolToVisibilityConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is not true;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class PageGapConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is int page && (page == 0) == (parameter is null);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public class BoolToVisConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public class NullToCollapsedConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is not (null or "");

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public class MinHeightToVisibilityConverter : IMultiValueConverter
{
    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        bool hasContent = values.Count > 0 && values[0] is true;
        double available = values.Count > 1 && values[1] is double h ? h : 0;
        double min = double.TryParse(parameter?.ToString(), NumberStyles.Any,
                                     CultureInfo.InvariantCulture, out double m) ? m : 0;

        return hasContent && available >= min;
    }

    public object[]? ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public class EqualityMultiConverter : IMultiValueConverter
{
    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values is null || values.Count < 2 || values.Any(v => v is null)) return false;
        var first = System.Convert.ToInt64(values[0]);
        return values.Skip(1).All(v => System.Convert.ToInt64(v) == first);
    }

    public object[]? ConvertBack(object? value, Type[] targetTypes, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public class FilterOptionDisplayConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string s ? s switch
        {
            "Any" => Resources.Strings.Manage_Opt_Any,
            "Free" => Resources.Strings.Manage_Opt_Free,
            "Paid" => Resources.Strings.Manage_Opt_Paid,
            "Hide adult" => Resources.Strings.Manage_Content_HideAdult,
            "Adult only" => Resources.Strings.Manage_Content_AdultOnly,
            "Recently added" => Resources.Strings.Manage_Sort_RecentlyAdded,
            "Name (A–Z)" => Resources.Strings.Manage_Sort_NameAZ,
            "Release date (newest)" => Resources.Strings.Manage_Sort_ReleaseNewest,
            "Metacritic" => Resources.Strings.Manage_Sort_Metacritic,
            "Most reviewed" => Resources.Strings.Manage_Sort_MostReviewed,
            "All" => Resources.Strings.Manage_PageSize_All,
            _ => s,
        } : value;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public class StatusToBrushConverter : IValueConverter
{
    private static readonly IBrush Available = new SolidColorBrush(Color.Parse("#22c55e"));
    private static readonly IBrush Unavailable = new SolidColorBrush(Color.Parse("#6b7280"));
    private static readonly IBrush Other = new SolidColorBrush(Color.Parse("#f97316"));

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        "available" => Available,
        "unavailable" => Unavailable,
        _ => Other,
    };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}