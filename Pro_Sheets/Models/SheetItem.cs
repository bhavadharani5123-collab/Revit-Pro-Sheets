using System.ComponentModel;
using Autodesk.Revit.DB;

namespace Pro_Sheets.Models
{
    public enum ExportStatus
    {
        Pending,
        Exporting,
        Done,
        Failed
    }

    public class SheetItem : INotifyPropertyChanged
    {
        private bool _isSelected;
        private string _customFileName = string.Empty;
        private string _progress = string.Empty;
        private ExportStatus _status = ExportStatus.Pending;
        private string _formatTag = string.Empty;

        public ElementId Id { get; set; } = ElementId.InvalidElementId;
        public bool IsSheet { get; set; } = true;

        public string Number { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Revision { get; set; } = string.Empty;
        public string Size { get; set; } = string.Empty;
        public string Orientation { get; set; } = string.Empty;

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected == value) return;
                _isSelected = value;
                OnPropertyChanged(nameof(IsSelected));
            }
        }

        public string CustomFileName
        {
            get => _customFileName;
            set
            {
                if (_customFileName == value) return;
                _customFileName = value;
                OnPropertyChanged(nameof(CustomFileName));
            }
        }

        /// <summary>The format badge label set when queued for export (PDF/DWG/etc.)</summary>
        public string FormatTag
        {
            get => _formatTag;
            set
            {
                if (_formatTag == value) return;
                _formatTag = value;
                OnPropertyChanged(nameof(FormatTag));
            }
        }

        /// <summary>Export status: Pending / Exporting / Done / Failed</summary>
        public ExportStatus Status
        {
            get => _status;
            set
            {
                if (_status == value) return;
                _status = value;
                OnPropertyChanged(nameof(Status));
                // Sync the progress text shown in the DataGrid
                Progress = value switch
                {
                    ExportStatus.Pending => "Pending",
                    ExportStatus.Exporting => "Exporting…",
                    ExportStatus.Done => "✓ Done",
                    ExportStatus.Failed => "✗ Failed",
                    _ => string.Empty
                };
            }
        }

        public string Progress
        {
            get => _progress;
            set
            {
                if (_progress == value) return;
                _progress = value;
                OnPropertyChanged(nameof(Progress));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        protected void OnPropertyChanged(string name) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
