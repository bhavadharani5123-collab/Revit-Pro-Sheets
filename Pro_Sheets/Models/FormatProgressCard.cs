using System.Windows.Media;
using Pro_Sheets.ViewModels;

namespace Pro_Sheets.Models
{
    public class FormatProgressCard : ObservableObject
    {
        private string _header = string.Empty;
        public string Header
        {
            get => _header;
            set => SetProperty(ref _header, value);
        }

        private string _formatTag = string.Empty;
        public string FormatTag
        {
            get => _formatTag;
            set => SetProperty(ref _formatTag, value);
        }

        private bool _isOverall;
        public bool IsOverall
        {
            get => _isOverall;
            set => SetProperty(ref _isOverall, value);
        }

        private int _total;
        public int Total
        {
            get => _total;
            set
            {
                if (SetProperty(ref _total, value))
                    UpdateRemaining();
            }
        }

        private int _completed;
        public int Completed
        {
            get => _completed;
            set
            {
                if (SetProperty(ref _completed, value))
                    UpdateRemaining();
            }
        }

        private int _failed;
        public int Failed
        {
            get => _failed;
            set
            {
                if (SetProperty(ref _failed, value))
                    UpdateRemaining();
            }
        }

        private int _skipped;
        public int Skipped
        {
            get => _skipped;
            set
            {
                if (SetProperty(ref _skipped, value))
                    UpdateRemaining();
            }
        }

        private int _remaining;
        public int Remaining
        {
            get => _remaining;
            set => SetProperty(ref _remaining, value);
        }

        private int _percent;
        public int Percent
        {
            get => _percent;
            set => SetProperty(ref _percent, value);
        }

        private string _statusText = "Ready";
        public string StatusText
        {
            get => _statusText;
            set => SetProperty(ref _statusText, value);
        }

        private System.Windows.Media.Brush _progressBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x10, 0xB9, 0x81));
        public System.Windows.Media.Brush ProgressBrush
        {
            get => _progressBrush;
            set => SetProperty(ref _progressBrush, value);
        }

        private System.Windows.Media.Brush _badgeBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xDC, 0x26, 0x26));
        public System.Windows.Media.Brush BadgeBrush
        {
            get => _badgeBrush;
            set => SetProperty(ref _badgeBrush, value);
        }

        private void UpdateRemaining()
        {
            Remaining = System.Math.Max(0, Total - Completed - Failed - Skipped);
            Percent = Total == 0 ? 0 : (int)System.Math.Round((Completed + Failed + Skipped) * 100.0 / Total);
        }
    }
}
