using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Pro_Sheets.Commands;
using Pro_Sheets.Models;
using Pro_Sheets.Services;

namespace Pro_Sheets.ViewModels
{
    public class ProSheetsViewModel : ObservableObject
    {
        private readonly Document _doc;
        private readonly RevitSheetService _sheetService;
        private readonly ExportExternalEventHandler _handler;
        private readonly ExternalEvent _externalEvent;
        private readonly CreateViewSheetSetEventHandler _setHandler;
        private readonly ExternalEvent _setExternalEvent;
        private readonly IntPtr _revitWindowHandle;
        private readonly System.Windows.Threading.Dispatcher _dispatcher;

        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
        private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);
        private const uint WM_NULL = 0x0000;

        /// <summary>
        /// Posts a WM_NULL message to Revit's main window handle to wake up Revit's message
        /// loop and immediately trigger processing of pending ExternalEvents.
        /// </summary>
        private void WakeUpRevit()
        {
            IntPtr hwnd = _revitWindowHandle;
            if (hwnd == IntPtr.Zero)
            {
                try { hwnd = System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle; } catch { }
            }
            if (hwnd != IntPtr.Zero)
            {
                try { PostMessage(hwnd, WM_NULL, IntPtr.Zero, IntPtr.Zero); } catch { }
            }
        }

        // ─── Tab navigation ────────────────────────────────────────────────
        private int _selectedTabIndex;
        public int SelectedTabIndex
        {
            get => _selectedTabIndex;
            set
            {
                SetProperty(ref _selectedTabIndex, value);
                OnPropertyChanged(nameof(IsSelectionTab));
                OnPropertyChanged(nameof(IsFormatTab));
                OnPropertyChanged(nameof(IsCreateTab));
                OnPropertyChanged(nameof(CanGoBack));
                OnPropertyChanged(nameof(CanGoNext));
                OnPropertyChanged(nameof(NextButtonText));

                // When entering Create tab, refresh export jobs list
                if (value == 2) PrepareExportJobs();
            }
        }

        public bool IsSelectionTab => SelectedTabIndex == 0;
        public bool IsFormatTab    => SelectedTabIndex == 1;
        public bool IsCreateTab    => SelectedTabIndex == 2;
        public bool CanGoBack      => SelectedTabIndex > 0 && !IsExporting;
        public bool CanGoNext      => SelectedTabIndex < 2 && !IsExporting;
        public string NextButtonText => SelectedTabIndex == 2 ? "Create" : "Next >";

        // ─── Mode (Sheets / Views) ─────────────────────────────────────────
        private bool _showSheets = true;
        private bool _showViews;
        private bool _viewsLoaded;

        public bool ShowSheets
        {
            get => _showSheets;
            set
            {
                if (value)
                {
                    _showSheets = true;
                    _showViews = false;
                    OnPropertyChanged(nameof(ShowSheets));
                    OnPropertyChanged(nameof(ShowViews));
                    OnPropertyChanged(nameof(NumberColumnHeader));
                    OnPropertyChanged(nameof(NameColumnHeader));
                    RefreshDisplayList();
                    UpdateStatusBar();
                }
            }
        }

        public bool ShowViews
        {
            get => _showViews;
            set
            {
                if (value)
                {
                    _showViews = true;
                    _showSheets = false;
                    OnPropertyChanged(nameof(ShowSheets));
                    OnPropertyChanged(nameof(ShowViews));
                    OnPropertyChanged(nameof(NumberColumnHeader));
                    OnPropertyChanged(nameof(NameColumnHeader));
                    EnsureViewsLoaded();
                    RefreshDisplayList();
                    UpdateStatusBar();
                }
            }
        }

        public string NumberColumnHeader => ShowViews ? "View Type" : "Sheet Number";
        public string NameColumnHeader => ShowViews ? "View Name" : "Sheet Name";

        // ─── Data collections ──────────────────────────────────────────────
        private ObservableCollection<SheetItem> _allSheets = new();
        private ObservableCollection<SheetItem> _allViews  = new();
        public ObservableCollection<SheetItem> DisplayedItems { get; } = new();
        public ObservableCollection<ExportJob> ExportJobs    { get; } = new();
        public ObservableCollection<ViewSheetSetItem> ViewSheetSets { get; } = new();

        // ─── Search / Filter ───────────────────────────────────────────────
        private string _searchText = string.Empty;
        public string SearchText
        {
            get => _searchText;
            set { SetProperty(ref _searchText, value); RefreshDisplayList(); }
        }

        private bool _showOnlyActive;
        public bool ShowOnlyActive
        {
            get => _showOnlyActive;
            set { SetProperty(ref _showOnlyActive, value); RefreshDisplayList(); }
        }

        // Master checkbox: null = indeterminate, true = all, false = none
        private bool? _masterSelected;
        public bool? MasterSelected
        {
            get => _masterSelected;
            set
            {
                if (_masterSelected == value) return;
                _masterSelected = value;
                OnPropertyChanged(nameof(MasterSelected));
                if (value.HasValue) ApplyMasterSelection(value.Value);
            }
        }

        // ─── Status bar ────────────────────────────────────────────────────
        private string _statusText = "0 sheets and 0 views selected. Total: 0";
        public string StatusText
        {
            get => _statusText;
            set => SetProperty(ref _statusText, value);
        }

        // ─── Count cards (bound to the header stat cards) ──────────────────
        public int TotalCount      => ShowViews ? _allViews.Count : _allSheets.Count;
        public int SelectedCount   => ShowViews ? _allViews.Count(s => s.IsSelected) : _allSheets.Count(s => s.IsSelected);
        public int UnselectedCount => ShowViews ? _allViews.Count(s => !s.IsSelected) : _allSheets.Count(s => !s.IsSelected);

        public string SelectionSummaryText
        {
            get
            {
                int selSheets = _allSheets.Count(s => s.IsSelected);
                int selViews  = _allViews.Count(v => v.IsSelected);
                int totalSel  = selSheets + selViews;
                if (selSheets > 0 && selViews > 0)
                    return $"{totalSel} selected ({selSheets} sheets, {selViews} views)";
                if (selViews > 0)
                    return $"{selViews} view{(selViews == 1 ? "" : "s")} selected";
                return $"{selSheets} sheet{(selSheets == 1 ? "" : "s")} selected";
            }
        }

        // ─── Format options ────────────────────────────────────────────────
        public ExportFormatOptions FormatOptions { get; } = new();

        // ─── Format setting selection (which format panel is displayed) ───────
        private string _activeFormat = "PDF";
        public string ActiveFormat
        {
            get => _activeFormat;
            set
            {
                if (SetProperty(ref _activeFormat, value))
                {
                    OnPropertyChanged(nameof(IsPdfActive));
                    OnPropertyChanged(nameof(IsDwgActive));
                    OnPropertyChanged(nameof(IsDgnActive));
                    OnPropertyChanged(nameof(IsDwfActive));
                    OnPropertyChanged(nameof(IsNwcActive));
                    OnPropertyChanged(nameof(IsIfcActive));
                    OnPropertyChanged(nameof(IsImgActive));
                }
            }
        }

        public bool IsPdfActive => ActiveFormat == "PDF";
        public bool IsDwgActive => ActiveFormat == "DWG";
        public bool IsDgnActive => ActiveFormat == "DGN";
        public bool IsDwfActive => ActiveFormat == "DWF";
        public bool IsNwcActive => ActiveFormat == "NWC";
        public bool IsIfcActive => ActiveFormat == "IFC";
        public bool IsImgActive => false;

        public ObservableCollection<string> DwgExportSetups { get; } = new();

        // ─── Create / Export ───────────────────────────────────────────────
        private string _exportFolder = Environment.GetFolderPath(Environment.SpecialFolder.Desktop) + "\\";
        public string ExportFolder
        {
            get => _exportFolder;
            set => SetProperty(ref _exportFolder, value);
        }

        private bool _splitByFormat;
        public bool SplitByFormat
        {
            get => _splitByFormat;
            set
            {
                if (SetProperty(ref _splitByFormat, value) && value)
                {
                    _saveAllSameFolder = false;
                    OnPropertyChanged(nameof(SaveAllSameFolder));
                    if (FormatOptions != null)
                        FormatOptions.SplitByFormat = true;
                }
                else if (!_splitByFormat && FormatOptions != null)
                {
                    FormatOptions.SplitByFormat = false;
                }
            }
        }

        private bool _saveAllSameFolder = true;
        public bool SaveAllSameFolder
        {
            get => _saveAllSameFolder;
            set
            {
                if (SetProperty(ref _saveAllSameFolder, value) && value)
                {
                    _splitByFormat = false;
                    OnPropertyChanged(nameof(SplitByFormat));
                    if (FormatOptions != null)
                        FormatOptions.SplitByFormat = false;
                }
                else if (!_saveAllSameFolder && FormatOptions != null)
                {
                    FormatOptions.SplitByFormat = true;
                }
            }
        }

        // Overall progress string shown in the Create tab header area
        private string _exportProgress = "Ready";
        public string ExportProgress
        {
            get => _exportProgress;
            set => SetProperty(ref _exportProgress, value);
        }

        // Progress bar value 0-100
        private int _exportProgressValue;
        public int ExportProgressValue
        {
            get => _exportProgressValue;
            set
            {
                if (SetProperty(ref _exportProgressValue, value))
                {
                    OnPropertyChanged(nameof(CompletedPercentText));
                }
            }
        }

        public string CompletedPercentText => $"Completed {ExportProgressValue}%";

        public ObservableCollection<FormatProgressCard> ProgressCards { get; } = new();

        private bool _isExporting;
        public bool IsExporting
        {
            get => _isExporting;
            set
            {
                SetProperty(ref _isExporting, value);
                OnPropertyChanged(nameof(CanCreate));
                OnPropertyChanged(nameof(CanGoBack));
                OnPropertyChanged(nameof(CanGoNext));
            }
        }
        public bool CanCreate => !IsExporting;

        // Result summary after export finishes
        private string _exportResult = string.Empty;
        public string ExportResult
        {
            get => _exportResult;
            set => SetProperty(ref _exportResult, value);
        }

        private bool _hasExportResult;
        public bool HasExportResult
        {
            get => _hasExportResult;
            set => SetProperty(ref _hasExportResult, value);
        }

        // ─── Commands ──────────────────────────────────────────────────────
        public ICommand NextCommand            { get; }
        public ICommand BackCommand            { get; }
        public ICommand BrowseFolderCommand    { get; }
        public ICommand CreateCommand          { get; }
        public ICommand ToggleSetFilterCommand { get; }
        public ICommand SelectFormatCommand    { get; }
        public ICommand OpenFilenameEditorCommand { get; }
        public ICommand SetPaperSizeCommand    { get; }
        public ICommand SetOrientationCommand  { get; }

        public CustomFilenameTemplate CurrentFilenameTemplate { get; set; } = new();

        public string FilterSetsDisplayText
        {
            get
            {
                var selected = ViewSheetSets.Where(s => s.IsSelected).ToList();
                if (selected.Count == 0) return "Filter by V/S Sets";
                if (selected.Count == 1) return selected[0].Name;
                return $"{selected.Count} Sets Selected";
            }
        }

        public ProSheetsViewModel(
            Document doc,
            ExportExternalEventHandler handler,
            ExternalEvent externalEvent)
            : this(doc, handler, externalEvent, new CreateViewSheetSetEventHandler(), externalEvent)
        {
        }

        public ProSheetsViewModel(
            Document doc,
            ExportExternalEventHandler handler,
            ExternalEvent externalEvent,
            CreateViewSheetSetEventHandler setHandler,
            ExternalEvent setExternalEvent,
            IntPtr revitWindowHandle = default)
        {
            _doc               = doc;
            _handler           = handler;
            _externalEvent     = externalEvent;
            _setHandler        = setHandler;
            _setExternalEvent  = setExternalEvent;
            _revitWindowHandle = revitWindowHandle;
            _sheetService      = new RevitSheetService(doc);
            _dispatcher        = System.Windows.Threading.Dispatcher.CurrentDispatcher;

            NextCommand            = new RelayCommand(GoNext);
            BackCommand            = new RelayCommand(GoBack, () => CanGoBack);
            BrowseFolderCommand    = new RelayCommand(BrowseFolder);
            CreateCommand          = new RelayCommand(ExecuteExport, () => CanCreate);
            ToggleSetFilterCommand = new RelayCommand(p => RefreshDisplayList());
            SelectFormatCommand    = new RelayCommand(p =>
            {
                if (p is string fmt && !string.IsNullOrWhiteSpace(fmt))
                    ActiveFormat = fmt;
            });
            OpenFilenameEditorCommand = new RelayCommand(OpenFilenameEditor);
            SetPaperSizeCommand    = new RelayCommand(p =>
            {
                if (p is string sz) SetPaperSize(sz);
            });
            SetOrientationCommand  = new RelayCommand(p =>
            {
                if (p is string ori) SetOrientation(ori);
            });

            FormatOptions.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == nameof(ExportFormatOptions.ExportDwg) && FormatOptions.ExportDwg)
                    ActiveFormat = "DWG";
                else if (e.PropertyName == nameof(ExportFormatOptions.ExportPdf) && FormatOptions.ExportPdf)
                    ActiveFormat = "PDF";
                else if (e.PropertyName == nameof(ExportFormatOptions.ExportDgn) && FormatOptions.ExportDgn)
                    ActiveFormat = "DGN";
                else if (e.PropertyName == nameof(ExportFormatOptions.ExportDwf) && FormatOptions.ExportDwf)
                    ActiveFormat = "DWF";
                else if (e.PropertyName == nameof(ExportFormatOptions.ExportNwc) && FormatOptions.ExportNwc)
                    ActiveFormat = "NWC";
                else if (e.PropertyName == nameof(ExportFormatOptions.ExportIfc) && FormatOptions.ExportIfc)
                    ActiveFormat = "IFC";
            };

            LoadData();
        }

        // ─── Data loading ──────────────────────────────────────────────────
        private void LoadData()
        {
            var sheets = _sheetService.GetSheets();
            _allSheets = new ObservableCollection<SheetItem>(sheets);
            foreach (var s in _allSheets) s.PropertyChanged += OnSheetSelectionChanged;

            ReloadViewSheetSets(null);

            // Load DWG export setups from Revit document
            var dwgSetups = DwgExportProvider.LoadExportSetups(_doc);
            DwgExportSetups.Clear();
            foreach (var setup in dwgSetups)
                DwgExportSetups.Add(setup);

            if (string.IsNullOrEmpty(FormatOptions.SelectedDwgExportSetup) && DwgExportSetups.Any())
                FormatOptions.SelectedDwgExportSetup = DwgExportSetups[0];

            RefreshDisplayList();
        }

        private void EnsureViewsLoaded()
        {
            if (_viewsLoaded) return;
            _viewsLoaded = true;

            var views = _sheetService.GetViews();
            _allViews.Clear();
            foreach (var v in views)
            {
                v.PropertyChanged += OnSheetSelectionChanged;
                if (CurrentFilenameTemplate != null && CurrentFilenameTemplate.SelectedItems?.Count > 0)
                {
                    var el = _doc.GetElement(v.Id);
                    v.CustomFileName = FilenameGeneratorService.GenerateFileName(_doc, el, CurrentFilenameTemplate);
                }
                _allViews.Add(v);
            }
            UpdateStatusBar();
        }

        public void ReloadViewSheetSets(string? selectName = null)
        {
            var sets = _sheetService.GetViewSheetSets();
            ViewSheetSets.Clear();
            foreach (var s in sets)
            {
                if (selectName != null && string.Equals(s.Name, selectName, StringComparison.OrdinalIgnoreCase))
                    s.IsSelected = true;

                s.PropertyChanged += (o, e) =>
                {
                    if (e.PropertyName == nameof(ViewSheetSetItem.IsSelected))
                    {
                        OnPropertyChanged(nameof(FilterSetsDisplayText));
                        RefreshDisplayList();
                    }
                };
                ViewSheetSets.Add(s);
            }
            OnPropertyChanged(nameof(FilterSetsDisplayText));
        }

        public void SaveNewViewSheetSet(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return;

            // Collect selected sheets and views
            var selectedIds = _allSheets.Concat(_allViews)
                .Where(x => x.IsSelected)
                .Select(x => x.Id)
                .ToList();

            if (selectedIds.Count == 0)
            {
                System.Windows.MessageBox.Show(
                    "Please select one or more sheets or views first before saving a set.",
                    "ProSheets",
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Warning);
                return;
            }

            _setHandler.Action = ViewSheetSetAction.Save;
            _setHandler.SetName = name;
            _setHandler.ViewIds = selectedIds;
            _setHandler.OnCompleted = (success, savedName, error) =>
            {
                _dispatcher.Invoke(() =>
                {
                    if (success)
                    {
                        ReloadViewSheetSets(savedName);
                        RefreshDisplayList();
                        System.Windows.MessageBox.Show(
                            $"View/Sheet Set '{savedName}' saved successfully and added to the set list.",
                            "ProSheets",
                            System.Windows.MessageBoxButton.OK,
                            System.Windows.MessageBoxImage.Information);
                    }
                    else
                    {
                        System.Windows.MessageBox.Show(
                            $"Failed to save View/Sheet Set: {error}",
                            "ProSheets",
                            System.Windows.MessageBoxButton.OK,
                            System.Windows.MessageBoxImage.Error);
                    }
                });
            };

            _setExternalEvent.Raise();
            WakeUpRevit();
        }

        public void DeleteSelectedViewSheetSets()
        {
            var toDelete = ViewSheetSets.Where(s => s.IsSelected).ToList();
            if (toDelete.Count == 0)
            {
                System.Windows.MessageBox.Show("Please select at least one View/Sheet Set in the dropdown to delete.", "ProSheets", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
                return;
            }

            var confirm = System.Windows.MessageBox.Show(
                $"Are you sure you want to delete {toDelete.Count} selected View/Sheet Set(s)?",
                "ProSheets — Confirm Delete",
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Question);

            if (confirm != System.Windows.MessageBoxResult.Yes) return;

            _setHandler.Action = ViewSheetSetAction.Delete;
            _setHandler.SetName = $"{toDelete.Count} set(s)";
            _setHandler.SetIdsToDelete = toDelete.Select(s => s.Id).ToList();
            _setHandler.OnCompleted = (success, name, error) =>
            {
                _dispatcher.Invoke(() =>
                {
                    ReloadViewSheetSets(null);
                    RefreshDisplayList();
                });
            };
            _setExternalEvent.Raise();
            WakeUpRevit();
        }

        private void RefreshDisplayList()
        {
            DisplayedItems.Clear();
            var source = ShowViews ? _allViews : _allSheets;

            var selectedSets = ViewSheetSets.Where(s => s.IsSelected).ToList();
            HashSet<ElementId>? allowedIds = null;
            if (selectedSets.Count > 0)
            {
                allowedIds = new HashSet<ElementId>();
                foreach (var s in selectedSets)
                {
                    var ids = _sheetService.GetViewIdsInSet(s.Id);
                    foreach (var id in ids) allowedIds.Add(id);
                }
            }

            foreach (var item in source)
            {
                if (allowedIds != null && !allowedIds.Contains(item.Id))
                    continue;

                bool matchesSearch = string.IsNullOrWhiteSpace(SearchText) ||
                    item.Number.IndexOf(SearchText, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    item.Name.IndexOf(SearchText, StringComparison.OrdinalIgnoreCase) >= 0;

                if (matchesSearch) DisplayedItems.Add(item);
            }

            UpdateStatusBar();
            UpdateMasterCheckbox();
        }

        private void OnSheetSelectionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SheetItem.IsSelected))
            {
                UpdateStatusBar();
                UpdateMasterCheckbox();
            }
        }

        private void UpdateStatusBar()
        {
            int selectedSheets = _allSheets.Count(s => s.IsSelected);
            int selectedViews  = _allViews.Count(v => v.IsSelected);
            int total          = selectedSheets + selectedViews;
            StatusText = $"{selectedSheets} sheets and {selectedViews} views selected. Total: {total}";
            OnPropertyChanged(nameof(TotalCount));
            OnPropertyChanged(nameof(SelectedCount));
            OnPropertyChanged(nameof(UnselectedCount));
            OnPropertyChanged(nameof(SelectionSummaryText));
        }

        private void UpdateMasterCheckbox()
        {
            var items = DisplayedItems;
            if (!items.Any()) { _masterSelected = false; OnPropertyChanged(nameof(MasterSelected)); return; }
            bool allSelected  = items.All(i => i.IsSelected);
            bool noneSelected = items.All(i => !i.IsSelected);
            _masterSelected = allSelected ? true : noneSelected ? false : (bool?)null;
            OnPropertyChanged(nameof(MasterSelected));
        }

        private void ApplyMasterSelection(bool selected)
        {
            foreach (var item in DisplayedItems)
                item.IsSelected = selected;
        }

        public void SetPaperSize(string size, IEnumerable<ExportJob>? targetJobs = null)
        {
            var list = targetJobs?.ToList();
            if (list == null || list.Count == 0)
            {
                var sel = ExportJobs.Where(j => j.IsSelected).ToList();
                list = sel.Count > 0 ? sel : ExportJobs.ToList();
            }

            foreach (var job in list)
            {
                job.Size = size;
                var sheetItem = _allSheets.FirstOrDefault(s => s.Id == job.ViewSheetId);
                if (sheetItem != null) sheetItem.Size = size;
                var viewItem = _allViews.FirstOrDefault(v => v.Id == job.ViewSheetId);
                if (viewItem != null) viewItem.Size = size;
            }
        }

        public void SetOrientation(string orientation, IEnumerable<ExportJob>? targetJobs = null)
        {
            var list = targetJobs?.ToList();
            if (list == null || list.Count == 0)
            {
                var sel = ExportJobs.Where(j => j.IsSelected).ToList();
                list = sel.Count > 0 ? sel : ExportJobs.ToList();
            }

            foreach (var job in list)
            {
                job.Orientation = orientation;
                var sheetItem = _allSheets.FirstOrDefault(s => s.Id == job.ViewSheetId);
                if (sheetItem != null) sheetItem.Orientation = orientation;
                var viewItem = _allViews.FirstOrDefault(v => v.Id == job.ViewSheetId);
                if (viewItem != null) viewItem.Orientation = orientation;
            }
        }

        // ─── Prepare Export Jobs ───────────────────────────────────────────
        /// <summary>
        /// Called when the user enters the Create tab.
        /// Validates selection and builds the ExportJobs list with format tags.
        /// When DWG is selected, exactly ONE DWG job per sheet/view is created;
        /// sheet images are handled inside that DWG output rather than separate jobs.
        /// </summary>
        private void PrepareExportJobs()
        {
            ExportJobs.Clear();
            ProgressCards.Clear();
            ExportResult = string.Empty;
            HasExportResult = false;

            EnsureViewsLoaded();
            if (CurrentFilenameTemplate != null && CurrentFilenameTemplate.SelectedItems?.Count > 0)
            {
                ApplyFilenameTemplate();
            }

            var selectedSheets = _allSheets.Where(s => s.IsSelected).ToList();
            var selectedViews  = _allViews.Where(v => v.IsSelected).ToList();
            var allSelected    = selectedSheets.Concat(selectedViews).ToList();

            if (allSelected.Count == 0)
            {
                ExportProgress = "No items selected — go back to Selection tab.";
                ExportProgressValue = 0;
                return;
            }

            bool anyFormat = FormatOptions.ExportPdf || FormatOptions.ExportDwg ||
                             FormatOptions.ExportDgn || FormatOptions.ExportDwf ||
                             FormatOptions.ExportNwc || FormatOptions.ExportIfc;

            if (!anyFormat)
            {
                ExportProgress = "No format selected — go back to Format tab.";
                ExportProgressValue = 0;
                return;
            }

            var jobs = ExportJobBuilder.BuildJobs(allSelected, FormatOptions);
            foreach (var job in jobs)
            {
                ExportJobs.Add(job);
            }

            // Build format cards for each active format
            var formatGroups = ExportJobs.GroupBy(j => j.FormatTag).OrderBy(g => g.Key).ToList();
            foreach (var group in formatGroups)
            {
                var card = new FormatProgressCard
                {
                    Header = group.Key,
                    FormatTag = group.Key,
                    Total = group.Count(),
                    Remaining = group.Count(),
                    Percent = 0,
                    StatusText = "Ready"
                };

                switch (group.Key)
                {
                    case "PDF":
                        card.BadgeBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xEF, 0x44, 0x44));
                        card.ProgressBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x10, 0xB9, 0x81));
                        break;
                    case "DWG":
                        card.BadgeBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x25, 0x63, 0xEB));
                        card.ProgressBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x25, 0x63, 0xEB));
                        break;
                    case "DGN":
                        card.BadgeBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xD9, 0x77, 0x06));
                        card.ProgressBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xD9, 0x77, 0x06));
                        break;
                    case "DWF":
                        card.BadgeBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xEA, 0x58, 0x0C));
                        card.ProgressBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xEA, 0x58, 0x0C));
                        break;
                    case "NWC":
                        card.BadgeBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x05, 0x96, 0x69));
                        card.ProgressBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x05, 0x96, 0x69));
                        break;
                    case "IFC":
                        card.BadgeBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x02, 0x84, 0xC7));
                        card.ProgressBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x02, 0x84, 0xC7));
                        break;
                }
                ProgressCards.Add(card);
            }

            // Always add Overall Progress card at end
            ProgressCards.Add(new FormatProgressCard
            {
                Header = "Overall Progress",
                FormatTag = "OVERALL",
                IsOverall = true,
                Total = ExportJobs.Count,
                Remaining = ExportJobs.Count,
                Percent = 0,
                StatusText = $"0 / {ExportJobs.Count} completed",
                BadgeBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x7C, 0x3A, 0xED)),
                ProgressBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x7C, 0x3A, 0xED))
            });

            UpdateQueueProgressSummary();
            ExportProgressValue = 0;
        }

        private void UpdateQueueProgressSummary()
        {
            int total = ExportJobs.Count;
            int completed = ExportJobs.Count(j => j.Status == ExportStatus.Done);
            int processing = ExportJobs.Count(j => j.Status == ExportStatus.Exporting);
            int failed = ExportJobs.Count(j => j.Status == ExportStatus.Failed);
            int remaining = Math.Max(0, total - completed - failed - processing);

            string prefix = (FormatOptions.ExportDwg && !FormatOptions.ExportPdf && !FormatOptions.ExportDgn && !FormatOptions.ExportDwf && !FormatOptions.ExportNwc && !FormatOptions.ExportIfc)
                ? "DWG Export"
                : "Export";

            ExportProgress = $"{prefix}   Total Jobs: {total}   Completed: {completed}   Processing: {processing}   Remaining: {remaining}   Failed: {failed}";

            // Update ProgressCards
            foreach (var card in ProgressCards)
            {
                if (card.IsOverall)
                {
                    card.Total = total;
                    card.Completed = completed;
                    card.Failed = failed;
                    card.Remaining = remaining;
                    card.Percent = total == 0 ? 0 : (int)Math.Round((completed + failed) * 100.0 / total);
                    card.StatusText = $"{completed} / {total} completed";
                }
                else
                {
                    var fmtJobs = ExportJobs.Where(j => j.FormatTag.Equals(card.FormatTag, StringComparison.OrdinalIgnoreCase)).ToList();
                    card.Total = fmtJobs.Count;
                    card.Completed = fmtJobs.Count(j => j.Status == ExportStatus.Done);
                    card.Failed = fmtJobs.Count(j => j.Status == ExportStatus.Failed);
                    card.Remaining = Math.Max(0, card.Total - card.Completed - card.Failed);
                    card.Percent = card.Total == 0 ? 0 : (int)Math.Round((card.Completed + card.Failed) * 100.0 / card.Total);
                    int current = card.Completed + card.Failed + 1;
                    if (card.Completed + card.Failed >= card.Total && card.Total > 0)
                        card.StatusText = $"{card.Completed} / {card.Total} completed";
                    else if (fmtJobs.Any(j => j.Status == ExportStatus.Exporting))
                        card.StatusText = $"Processing {card.FormatTag} {Math.Min(current, card.Total)} of {card.Total}...";
                    else
                        card.StatusText = card.Total > 0 ? $"Ready ({card.Total} items)" : "Ready";
                }
            }

            OnPropertyChanged(nameof(CompletedPercentText));
        }

        // ─── Navigation ────────────────────────────────────────────────────
        private void GoNext()
        {
            if (IsExporting) return;

            if (SelectedTabIndex == 0)
            {
                // Validate: must have at least one item selected
                int total = _allSheets.Count(s => s.IsSelected) + _allViews.Count(v => v.IsSelected);
                if (total == 0)
                {
                    System.Windows.MessageBox.Show(
                        "Please select at least one sheet or view before continuing.",
                        "ProSheets — No Selection",
                        System.Windows.MessageBoxButton.OK,
                        System.Windows.MessageBoxImage.Warning);
                    return;
                }
                SelectedTabIndex = 1;
            }
            else if (SelectedTabIndex == 1)
            {
                // Validate: must have at least one format selected
                bool anyFormat = FormatOptions.ExportPdf || FormatOptions.ExportDwg ||
                                 FormatOptions.ExportDgn || FormatOptions.ExportDwf ||
                                 FormatOptions.ExportNwc || FormatOptions.ExportIfc;
                if (!anyFormat)
                {
                    System.Windows.MessageBox.Show(
                        "Please select at least one export format before continuing.",
                        "ProSheets — No Format",
                        System.Windows.MessageBoxButton.OK,
                        System.Windows.MessageBoxImage.Warning);
                    return;
                }

                // Show CAD warning notice popup when advancing from Configuration to Publishing
                var activeWindow = System.Windows.Application.Current?.Windows
                    .OfType<System.Windows.Window>()
                    .FirstOrDefault(w => w.IsActive);
                bool confirmed = Views.ExportWarningDialog.ShowDialog(activeWindow);
                if (!confirmed)
                {
                    // User clicked Cancel: stay on Configuration tab
                    return;
                }

                SelectedTabIndex = 2;
            }
            else if (SelectedTabIndex == 2)
            {
                ExecuteExport();
            }
        }

        private void GoBack()
        {
            if (!IsExporting && SelectedTabIndex > 0)
                SelectedTabIndex--;
        }

        // ─── Browse folder ─────────────────────────────────────────────────
        private void BrowseFolder()
        {
            using var dialog = new System.Windows.Forms.FolderBrowserDialog
            {
                Description  = "Select Export Destination Folder",
                SelectedPath = ExportFolder
            };
            if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                ExportFolder = dialog.SelectedPath.TrimEnd('\\') + "\\";
        }

        // ─── Export execution ──────────────────────────────────────────────
        private void ExecuteExport()
        {
            // ── Step 1: Validate ─────────────────────────────────────────
            if (ExportJobs.Count == 0)
            {
                System.Windows.MessageBox.Show(
                    "No items to export. Please go back and make a selection.",
                    "ProSheets", System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Warning);
                return;
            }

            if (string.IsNullOrWhiteSpace(ExportFolder))
            {
                System.Windows.MessageBox.Show(
                    "Please choose an output folder.",
                    "ProSheets", System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Warning);
                return;
            }

            // ── Step 2: Mark all as Pending ──────────────────────────────
            IsExporting = true;
            ExportProgressValue = 0;
            UpdateQueueProgressSummary();
            HasExportResult = false;
            ExportResult = string.Empty;

            foreach (var job in ExportJobs)
                job.Status = ExportStatus.Pending;

            // ── Step 3: Build progress handler (UI updates only) ────────
            var allSelected = _allSheets.Where(s => s.IsSelected)
                               .Concat(_allViews.Where(v => v.IsSelected))
                               .ToList();

            var progressHandler = new Progress<(string format, string sheetNumber, int percent, ExportStatus status)>(report =>
            {
                _dispatcher.InvokeAsync(() =>
                {
                    // The export service mutates job.Status directly on the shared ExportJob objects.
                    // Here we only update the progress bar and per-format cards — finalization is
                    // handled exclusively by OnCompleted to avoid race conditions.
                    int total     = ExportJobs.Count;
                    int completed = ExportJobs.Count(j => j.Status == ExportStatus.Done);
                    int failed    = ExportJobs.Count(j => j.Status == ExportStatus.Failed);

                    // Drive progress bar from actual job completion ratio, not the per-format percent
                    ExportProgressValue = total == 0 ? 0 : (int)Math.Round((completed + failed) * 100.0 / total);

                    UpdateQueueProgressSummary();
                });
            });

            // ── Step 4: Set handler parameters & raise ExternalEvent ─────
            _handler.Jobs          = ExportJobs.ToList();
            _handler.Items         = allSelected;
            _handler.OutputFolder  = ExportFolder;
            _handler.SplitByFormat = SplitByFormat;
            _handler.FormatOptions = FormatOptions;
            _handler.Progress      = progressHandler;

            // OnCompleted fires on the Revit thread after Execute() finishes (via Dispatcher.InvokeAsync).
            // This is the authoritative trigger for FinalizeExport() — it always runs, even if a
            // progress report was dropped or an exception was silently swallowed.
            _handler.OnCompleted = () =>
            {
                _dispatcher.InvokeAsync(() =>
                {
                    // Sweep: any job still Pending or Exporting is stuck — mark Failed.
                    foreach (var job in ExportJobs)
                    {
                        if (job.Status == ExportStatus.Pending ||
                            job.Status == ExportStatus.Exporting)
                        {
                            job.Status = ExportStatus.Failed;
                        }
                    }

                    int total     = ExportJobs.Count;
                    int completed = ExportJobs.Count(j => j.Status == ExportStatus.Done);
                    int failed    = ExportJobs.Count(j => j.Status == ExportStatus.Failed);
                    ExportProgressValue = total == 0 ? 100 : (int)Math.Round((completed + failed) * 100.0 / total);
                    UpdateQueueProgressSummary();
                    FinalizeExport();
                });
            };

            var result = _externalEvent.Raise();
            if (result == ExternalEventRequest.Accepted)
            {
                // Kick Revit's message loop immediately to unblock GetMessage on the main thread
                WakeUpRevit();

                // Recurring watchdog: pulses WM_NULL until Revit enters Idle and runs Execute()
                var wakeTimer = new System.Windows.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(50)
                };
                int ticks = 0;
                wakeTimer.Tick += (s, e) =>
                {
                    ticks++;
                    if (_handler.IsExecuting || !IsExporting || ticks > 60)
                    {
                        wakeTimer.Stop();
                        if (ticks > 60 && !_handler.IsExecuting && IsExporting)
                        {
                            // Revit never processed the event in 3 seconds (e.g. user in sketch mode or modal dialog)
                            foreach (var j in ExportJobs)
                            {
                                if (j.Status == ExportStatus.Pending)
                                    j.Status = ExportStatus.Failed;
                            }
                            FinalizeExport();
                            System.Windows.MessageBox.Show(
                                "Revit is currently busy or waiting for user interaction.\n\nPlease ensure Revit is not in sketch/edit mode, has no open dialogs, and try clicking the Revit window.",
                                "Sheet Flow — Export Idle Timeout",
                                System.Windows.MessageBoxButton.OK,
                                System.Windows.MessageBoxImage.Warning);
                        }
                        return;
                    }
                    WakeUpRevit();
                };
                wakeTimer.Start();
            }
            else
            {
                // ExternalEvent was not accepted by Revit (e.g. Revit is busy, in sketch/edit mode, or modal dialog is open).
                // Never attempt to call RevitExportService synchronously from the WPF UI thread, as off-thread
                // Revit API execution in Revit 2026/2027 causes an immediate fatal crash (0xc0000005).
                ExportProgress = $"Export could not start: Revit returned {result}.";
                foreach (var job in ExportJobs)
                {
                    if (job.Status == ExportStatus.Pending ||
                        job.Status == ExportStatus.Exporting)
                    {
                        job.Status = ExportStatus.Failed;
                    }
                }
                FinalizeExport();
                System.Windows.MessageBox.Show(
                    $"Revit was unable to accept the export request ({result}).\n\nPlease ensure Revit is not in sketch/edit mode, has no open modal dialogs, and try again.",
                    "Sheet Flow",
                    System.Windows.MessageBoxButton.OK,
                    System.Windows.MessageBoxImage.Warning);
            }
        }

        private void FinalizeExport()
        {
            IsExporting = false;
            ExportProgressValue = 100;

            int done   = ExportJobs.Count(j => j.Status == ExportStatus.Done);
            int failed = ExportJobs.Count(j => j.Status == ExportStatus.Failed);
            int total  = ExportJobs.Count;

            UpdateQueueProgressSummary();

            var sb = new System.Text.StringBuilder();

            string statusHeader = failed == 0
                ? $"SUCCESS: {done} file(s) exported to:"
                : $"PARTIAL: {done} succeeded, {failed} failed.";

            string targetFolderMsg = SplitByFormat
                ? $"{ExportFolder} (split by format subfolders)"
                : ExportFolder;

            sb.AppendLine(statusHeader);
            sb.AppendLine(targetFolderMsg);
            sb.AppendLine();

            var dwgJobs = ExportJobs.Where(j => j.Format == ExportFormat.Dwg).ToList();
            if (dwgJobs.Any())
            {
                foreach (var job in dwgJobs)
                {
                    sb.AppendLine("DWG");
                    string fileName = !string.IsNullOrEmpty(job.OutputFileName) ? job.OutputFileName : $"{job.SheetNumber}.dwg";
                    string symbol = job.Status == ExportStatus.Done
                        ? (string.IsNullOrEmpty(job.WarningMessage) ? "✓" : "⚠")
                        : "✗";
                    sb.AppendLine($"{symbol} {fileName}");

                    if (!string.IsNullOrEmpty(job.WarningMessage))
                    {
                        sb.AppendLine($"  Warning: {job.WarningMessage}");
                    }

                    if (job.DwgSettings?.BindImagesAsOle == true)
                    {
                        sb.AppendLine($"  Images: {job.ImagesEmbeddedCount} embedded as OLE");
                        sb.AppendLine($"  External images: {job.ExternalImagesCount}");
                    }
                    else if (job.ExternalImagesCount > 0)
                    {
                        sb.AppendLine($"  External images: {job.ExternalImagesCount} (normal raster references)");
                    }

                    if (job.Status == ExportStatus.Done)
                    {
                        sb.AppendLine(job.PcpCleaned ? "  PCP: cleaned" : "  PCP: preserved");
                    }
                    else
                    {
                        sb.AppendLine("  PCP: preserved for diagnostics");
                    }
                    sb.AppendLine();
                }
            }

            var otherJobs = ExportJobs.Where(j => j.Format != ExportFormat.Dwg).ToList();
            if (otherJobs.Any())
            {
                var otherGroups = otherJobs.GroupBy(j => j.FormatTag).OrderBy(g => g.Key);
                foreach (var grp in otherGroups)
                {
                    sb.AppendLine(grp.Key);
                    foreach (var job in grp)
                    {
                        string symbol = job.Status == ExportStatus.Done
                            ? (string.IsNullOrEmpty(job.WarningMessage) ? "✓" : "⚠")
                            : "✗";
                        string fn = !string.IsNullOrEmpty(job.OutputFileName) ? job.OutputFileName : $"{job.SheetNumber}.{grp.Key.ToLowerInvariant()}";
                        sb.AppendLine($"{symbol} {fn}");

                        if (!string.IsNullOrEmpty(job.WarningMessage))
                        {
                            sb.AppendLine($"  Warning: {job.WarningMessage}");
                        }
                    }
                    sb.AppendLine();
                }
            }

            ExportResult    = sb.ToString().TrimEnd();
            HasExportResult = true;
        }

        private void OpenFilenameEditor()
        {
            var vm = new CustomFilenameEditorViewModel(_doc, CurrentFilenameTemplate);
            var window = new Views.CustomFilenameEditorWindow(vm);

            try
            {
                window.Owner = System.Windows.Application.Current?.Windows.OfType<System.Windows.Window>().FirstOrDefault(w => w.IsActive)
                               ?? System.Windows.Application.Current?.MainWindow;
            }
            catch { }

            if (window.ShowDialog() == true)
            {
                CurrentFilenameTemplate = window.ResultTemplate;
                ApplyFilenameTemplate();
            }
        }

        public void ApplyFilenameTemplate()
        {
            if (CurrentFilenameTemplate == null) return;

            foreach (var item in _allSheets)
            {
                var el = _doc.GetElement(item.Id);
                item.CustomFileName = FilenameGeneratorService.GenerateFileName(_doc, el, CurrentFilenameTemplate);
            }

            foreach (var item in _allViews)
            {
                var el = _doc.GetElement(item.Id);
                item.CustomFileName = FilenameGeneratorService.GenerateFileName(_doc, el, CurrentFilenameTemplate);
            }
        }
    }
}
