using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using DriverUpdate.Core.Models;

namespace DriverUpdate.App.Converters
{
    public class StatusColorConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is DriverStatus status)
            {
                switch (status)
                {
                    case DriverStatus.UpdateAvailable:
                        return new SolidColorBrush(Color.FromRgb(33, 115, 70)); // Verde escuro
                    case DriverStatus.UpToDate:
                        return new SolidColorBrush(Color.FromRgb(50, 100, 180)); // Azul
                    case DriverStatus.Checking:
                        return new SolidColorBrush(Color.FromRgb(180, 120, 20)); // Laranja
                    case DriverStatus.NotFound:
                        return new SolidColorBrush(Color.FromRgb(110, 110, 110)); // Cinza
                    case DriverStatus.Error:
                        return new SolidColorBrush(Color.FromRgb(180, 40, 40)); // Vermelho
                    default:
                        return new SolidColorBrush(Color.FromRgb(70, 70, 70));
                }
            }

            return new SolidColorBrush(Colors.Black);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    public class BooleanToVisibilityConverter : IValueConverter
    {
        public bool Invert { get; set; }

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            bool val = value is bool b && b;
            if (Invert) val = !val;
            return val ? Visibility.Visible : Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}
