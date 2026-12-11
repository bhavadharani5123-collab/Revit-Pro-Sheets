using System.Collections.ObjectModel;

namespace Pro_Sheets.Models
{
    public class CustomFilenameTemplate
    {
        public ObservableCollection<FilenameTemplateItem> SelectedItems { get; set; } = new();
        public bool UseFieldSeparator { get; set; } = true;
        public string FieldSeparator { get; set; } = "-";
        public bool IncludeProjectInfo { get; set; } = false;

        public CustomFilenameTemplate Clone()
        {
            var clone = new CustomFilenameTemplate
            {
                UseFieldSeparator = UseFieldSeparator,
                FieldSeparator = FieldSeparator,
                IncludeProjectInfo = IncludeProjectInfo
            };
            foreach (var item in SelectedItems)
            {
                clone.SelectedItems.Add(new FilenameTemplateItem
                {
                    Type = item.Type,
                    Name = item.Name
                });
            }
            return clone;
        }
    }
}
