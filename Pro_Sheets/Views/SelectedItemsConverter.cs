using System.Collections.Generic;
using System.Globalization;
using System.Windows.Data;
using Pro_Sheets.Models;

namespace Pro_Sheets.Views
{
    /// <summary>
    /// Returns only selected SheetItems from the full list.
    /// Used by the Create tab's export summary grid.
    /// </summary>
    public class SelectedItemsConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is IEnumerable<SheetItem> items)
                return items.Where(i => i.IsSelected).ToList();
            return value;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotImplementedException();
    }
}
