namespace Pro_Sheets.Models
{
    public enum FilenameItemType
    {
        Parameter,
        CustomField,
        CustomSeparator
    }

    public class FilenameTemplateItem
    {
        public FilenameItemType Type { get; set; } = FilenameItemType.Parameter;
        public string Name { get; set; } = string.Empty;

        public override string ToString() => Name;
    }
}
