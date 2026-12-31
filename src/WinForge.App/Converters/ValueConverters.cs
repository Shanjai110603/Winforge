using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;

namespace WinForge.App.Converters;

public class StringNotEmptyConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is string str)
        {
            return !string.IsNullOrWhiteSpace(str);
        }
        if (value is int count)
        {
            return count > 0;
        }
        return false;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        throw new NotImplementedException();
    }
}

public class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is bool b)
        {
            return b ? Visibility.Visible : Visibility.Collapsed;
        }
        return Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        if (value is Visibility v)
        {
            return v == Visibility.Visible;
        }
        return false;
    }
}

public class BoolNegationConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is bool b)
        {
            if (targetType == typeof(Visibility))
            {
                return b ? Visibility.Collapsed : Visibility.Visible;
            }
            return !b;
        }
        return false;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        if (value is bool b) return !b;
        if (value is Visibility v) return v != Visibility.Visible;
        return false;
    }
}

public class HexToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is string hex && !string.IsNullOrWhiteSpace(hex))
        {
            try
            {
                hex = hex.Trim().TrimStart('#');
                byte a = 255;
                int offset = 0;
                if (hex.Length == 8)
                {
                    a = System.Convert.ToByte(hex.Substring(0, 2), 16);
                    offset = 2;
                }
                else if (hex.Length != 6)
                {
                    return new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
                }

                byte r = System.Convert.ToByte(hex.Substring(offset, 2), 16);
                byte g = System.Convert.ToByte(hex.Substring(offset + 2, 2), 16);
                byte b = System.Convert.ToByte(hex.Substring(offset + 4, 2), 16);

                return new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(a, r, g, b));
            }
            catch { }
        }
        return new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        throw new NotImplementedException();
    }
}
