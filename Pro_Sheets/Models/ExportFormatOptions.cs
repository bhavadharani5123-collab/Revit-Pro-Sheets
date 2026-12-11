using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Pro_Sheets.Models
{
    public class ExportFormatOptions : INotifyPropertyChanged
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

        // Format toggles
        private bool _exportPdf = true;
        public bool ExportPdf { get => _exportPdf; set => SetProperty(ref _exportPdf, value); }

        private bool _exportDwg;
        public bool ExportDwg { get => _exportDwg; set => SetProperty(ref _exportDwg, value); }

        private bool _exportDgn;
        public bool ExportDgn { get => _exportDgn; set => SetProperty(ref _exportDgn, value); }

        private bool _exportDwf;
        public bool ExportDwf { get => _exportDwf; set => SetProperty(ref _exportDwf, value); }

        private bool _exportNwc;
        public bool ExportNwc { get => _exportNwc; set => SetProperty(ref _exportNwc, value); }

        private bool _exportIfc;
        public bool ExportIfc { get => _exportIfc; set => SetProperty(ref _exportIfc, value); }

        private bool _exportImg;
        public bool ExportImg { get => _exportImg; set => SetProperty(ref _exportImg, value); }

        // File organization
        private bool _splitByFormat;
        public bool SplitByFormat { get => _splitByFormat; set => SetProperty(ref _splitByFormat, value); }

        // DWG Settings
        private string _selectedDwgExportSetup = string.Empty;
        public string SelectedDwgExportSetup
        {
            get => _selectedDwgExportSetup;
            set => SetProperty(ref _selectedDwgExportSetup, value);
        }

        private bool _dwgExportViewsAsExternalReferences;
        public bool DwgExportViewsAsExternalReferences
        {
            get => _dwgExportViewsAsExternalReferences;
            set => SetProperty(ref _dwgExportViewsAsExternalReferences, value);
        }

        private bool _dwgBindImagesAsOle = false;
        public bool DwgBindImagesAsOle
        {
            get => _dwgBindImagesAsOle;
            set => SetProperty(ref _dwgBindImagesAsOle, value);
        }

        private bool _dwgCleanPcpFiles = true;
        public bool DwgCleanPcpFiles
        {
            get => _dwgCleanPcpFiles;
            set => SetProperty(ref _dwgCleanPcpFiles, value);
        }

        public DwgExportSettings ToDwgExportSettings()
        {
            return new DwgExportSettings
            {
                ExportSetupName = SelectedDwgExportSetup,
                ExportViewsAndLinksAsExternalReferences = DwgExportViewsAsExternalReferences,
                BindImagesAsOle = DwgBindImagesAsOle,
                CleanPcpFilesAfterExport = DwgCleanPcpFiles
            };
        }


        // PDF / Paper Placement
        private bool _paperPlacementCenter = true;
        public bool PaperPlacementCenter
        {
            get => _paperPlacementCenter;
            set
            {
                if (SetProperty(ref _paperPlacementCenter, value) && value)
                {
                    _paperPlacementOffset = false;
                    OnPropertyChanged(nameof(PaperPlacementOffset));
                    OnPropertyChanged(nameof(IsUserDefinedOffset));
                }
            }
        }

        private bool _paperPlacementOffset;
        public bool PaperPlacementOffset
        {
            get => _paperPlacementOffset;
            set
            {
                if (SetProperty(ref _paperPlacementOffset, value) && value)
                {
                    _paperPlacementCenter = false;
                    OnPropertyChanged(nameof(PaperPlacementCenter));
                    OnPropertyChanged(nameof(IsUserDefinedOffset));
                }
            }
        }

        private string _offsetMargin = "Printer Limit";
        public string OffsetMargin
        {
            get => _offsetMargin;
            set
            {
                if (SetProperty(ref _offsetMargin, value))
                {
                    OnPropertyChanged(nameof(IsUserDefinedOffset));
                }
            }
        }

        public bool IsUserDefinedOffset => PaperPlacementOffset && OffsetMargin == "User Defined";

        private double _offsetX;
        public double OffsetX
        {
            get => _offsetX;
            set
            {
                if (SetProperty(ref _offsetX, value))
                {
                    OnPropertyChanged(nameof(OffsetXText));
                }
            }
        }

        private double _offsetY;
        public double OffsetY
        {
            get => _offsetY;
            set
            {
                if (SetProperty(ref _offsetY, value))
                {
                    OnPropertyChanged(nameof(OffsetYText));
                }
            }
        }

        public string OffsetXText
        {
            get => $"{OffsetX:0.00}mm";
            set
            {
                string raw = (value ?? string.Empty).Trim();
                if (raw.EndsWith("mm", StringComparison.OrdinalIgnoreCase))
                    raw = raw.Substring(0, raw.Length - 2).Trim();

                if (double.TryParse(raw, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double val))
                {
                    OffsetX = val;
                }
                else if (double.TryParse(raw, out double valLocal))
                {
                    OffsetX = valLocal;
                }
                OnPropertyChanged(nameof(OffsetXText));
            }
        }

        public string OffsetYText
        {
            get => $"{OffsetY:0.00}mm";
            set
            {
                string raw = (value ?? string.Empty).Trim();
                if (raw.EndsWith("mm", StringComparison.OrdinalIgnoreCase))
                    raw = raw.Substring(0, raw.Length - 2).Trim();

                if (double.TryParse(raw, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double val))
                {
                    OffsetY = val;
                }
                else if (double.TryParse(raw, out double valLocal))
                {
                    OffsetY = valLocal;
                }
                OnPropertyChanged(nameof(OffsetYText));
            }
        }

        // Zoom
        private bool _zoomFitPage;
        public bool ZoomFitPage
        {
            get => _zoomFitPage;
            set
            {
                if (SetProperty(ref _zoomFitPage, value) && value)
                {
                    _zoomCustom = false;
                    OnPropertyChanged(nameof(ZoomCustom));
                }
            }
        }

        private bool _zoomCustom = true;
        public bool ZoomCustom
        {
            get => _zoomCustom;
            set
            {
                if (SetProperty(ref _zoomCustom, value) && value)
                {
                    _zoomFitPage = false;
                    OnPropertyChanged(nameof(ZoomFitPage));
                }
            }
        }

        private int _zoomPercentage = 100;
        public int ZoomPercentage { get => _zoomPercentage; set => SetProperty(ref _zoomPercentage, value); }

        // Printer
        private string _printerName = "PDF24";
        public string PrinterName { get => _printerName; set => SetProperty(ref _printerName, value); }

        // Hidden Line Views
        private bool _hiddenLineVector = true;
        public bool HiddenLineVector
        {
            get => _hiddenLineVector;
            set
            {
                if (SetProperty(ref _hiddenLineVector, value) && value)
                {
                    _hiddenLineRaster = false;
                    OnPropertyChanged(nameof(HiddenLineRaster));
                }
            }
        }

        private bool _hiddenLineRaster;
        public bool HiddenLineRaster
        {
            get => _hiddenLineRaster;
            set
            {
                if (SetProperty(ref _hiddenLineRaster, value) && value)
                {
                    _hiddenLineVector = false;
                    OnPropertyChanged(nameof(HiddenLineVector));
                }
            }
        }

        // Appearance
        private string _rasterQuality = "High";
        public string RasterQuality { get => _rasterQuality; set => SetProperty(ref _rasterQuality, value); }

        private string _colors = "Color";
        public string Colors { get => _colors; set => SetProperty(ref _colors, value); }

        // Options
        private bool _viewLinksInBlue = false;
        public bool ViewLinksInBlue { get => _viewLinksInBlue; set => SetProperty(ref _viewLinksInBlue, value); }

        private bool _hideRefWorkPlanes = true;
        public bool HideRefWorkPlanes { get => _hideRefWorkPlanes; set => SetProperty(ref _hideRefWorkPlanes, value); }

        private bool _hideUnreferencedViewTags = true;
        public bool HideUnreferencedViewTags { get => _hideUnreferencedViewTags; set => SetProperty(ref _hideUnreferencedViewTags, value); }

        private bool _hideScopeBoxes = true;
        public bool HideScopeBoxes { get => _hideScopeBoxes; set => SetProperty(ref _hideScopeBoxes, value); }

        private bool _hideCropBoundaries = true;
        public bool HideCropBoundaries { get => _hideCropBoundaries; set => SetProperty(ref _hideCropBoundaries, value); }

        private bool _replaceHalftoneWithThinLines = false;
        public bool ReplaceHalftoneWithThinLines { get => _replaceHalftoneWithThinLines; set => SetProperty(ref _replaceHalftoneWithThinLines, value); }

        private bool _regionEdgesMaskCoincidentLines = true;
        public bool RegionEdgesMaskCoincidentLines { get => _regionEdgesMaskCoincidentLines; set => SetProperty(ref _regionEdgesMaskCoincidentLines, value); }

        // File output
        private bool _createSeparateFiles = true;
        public bool CreateSeparateFiles
        {
            get => _createSeparateFiles;
            set
            {
                if (SetProperty(ref _createSeparateFiles, value) && value)
                {
                    _combineIntoSingleFile = false;
                    OnPropertyChanged(nameof(CombineIntoSingleFile));
                }
            }
        }

        private bool _combineIntoSingleFile;
        public bool CombineIntoSingleFile
        {
            get => _combineIntoSingleFile;
            set
            {
                if (SetProperty(ref _combineIntoSingleFile, value) && value)
                {
                    _createSeparateFiles = false;
                    OnPropertyChanged(nameof(CreateSeparateFiles));
                }
            }
        }

        private bool _keepPaperSizeAndOrientation;
        public bool KeepPaperSizeAndOrientation { get => _keepPaperSizeAndOrientation; set => SetProperty(ref _keepPaperSizeAndOrientation, value); }
    }
}
