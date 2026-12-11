using System.ComponentModel;
using System.Runtime.CompilerServices;
using Autodesk.Revit.DB;

namespace Pro_Sheets.Models
{
    /// <summary>
    /// Represents a single atomic export job in the ProSheets queue.
    /// Exactly one DWG job is created per selected sheet/view;
    /// images placed on the sheet are handled as part of the sheet's DWG output.
    /// </summary>
    public class ExportJob : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

        private bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
        {
            if (Equals(field, value)) return false;
            field = value;
            OnPropertyChanged(propertyName);
            return true;
        }

        public ElementId ViewSheetId { get; set; } = ElementId.InvalidElementId;
        public bool IsSheet { get; set; } = true;
        public string SheetNumber { get; set; } = string.Empty;
        public string SheetName { get; set; } = string.Empty;
        public string CustomFilename { get; set; } = string.Empty;
        public ExportFormat Format { get; set; }
        public DwgExportSettings? DwgSettings { get; set; }

        private bool _isSelected;
        public bool IsSelected
        {
            get => _isSelected;
            set => SetProperty(ref _isSelected, value);
        }

        private string _size = string.Empty;
        public string Size
        {
            get => _size;
            set => SetProperty(ref _size, value);
        }

        private string _orientation = string.Empty;
        public string Orientation
        {
            get => _orientation;
            set => SetProperty(ref _orientation, value);
        }

        private ExportStatus _status = ExportStatus.Pending;
        public ExportStatus Status
        {
            get => _status;
            set
            {
                if (SetProperty(ref _status, value))
                {
                    OnPropertyChanged(nameof(ProgressText));
                }
            }
        }

        public int ImagesEmbeddedCount { get; set; }
        public int ExternalImagesCount { get; set; }
        public bool PcpCleaned { get; set; }
        public string? WarningMessage { get; set; }
        public string OutputFileName { get; set; } = string.Empty;

        public string ProgressText
        {
            get
            {
                if (Status == ExportStatus.Done)
                {
                    if (!string.IsNullOrEmpty(WarningMessage)) return "Done ⚠";
                    if (Format == ExportFormat.Dwg && ImagesEmbeddedCount > 0)
                        return $"Done ✓ ({ImagesEmbeddedCount} OLE)";
                    return "Done ✓";
                }
                return Status switch
                {
                    ExportStatus.Pending => "Pending",
                    ExportStatus.Exporting => "Exporting…",
                    ExportStatus.Failed => "Failed ✗",
                    _ => Status.ToString()
                };
            }
        }

        public List<string> LogMessages { get; } = new();

        public void AddLog(string message)
        {
            var formatted = $"[{DateTime.Now:HH:mm:ss}] {message}";
            LogMessages.Add(formatted);
            System.Diagnostics.Trace.WriteLine($"[ProSheets ExportJob {SheetNumber}] {formatted}");
        }

        public string FormatTag => Format switch
        {
            ExportFormat.Pdf => "PDF",
            ExportFormat.Dwg => "DWG",
            ExportFormat.Dgn => "DGN",
            ExportFormat.Dwf => "DWF",
            ExportFormat.Nwc => "NWC",
            ExportFormat.Ifc => "IFC",
            _ => Format.ToString().ToUpperInvariant()
        };
    }
}
