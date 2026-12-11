using System.Windows;
using System.Windows.Input;
using Pro_Sheets.ViewModels;
using Pro_Sheets.Services;

namespace Pro_Sheets.Views
{
    public partial class ProSheetsWindow : Window
    {
        public ProSheetsWindow(ProSheetsViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
            LoadPrinters();
        }

        private void LoadPrinters()
        {
            // Populate printer list in the background to prevent startup freezing
            System.Threading.Tasks.Task.Run(() =>
            {
                var list = new System.Collections.Generic.List<string>();
                try
                {
                    foreach (string printer in System.Drawing.Printing.PrinterSettings.InstalledPrinters)
                        list.Add(printer);
                }
                catch { }

                Dispatcher.BeginInvoke(new System.Action(() =>
                {
                    try
                    {
                        foreach (var p in list)
                            PrinterCombo.Items.Add(p);

                        var vm = (ProSheetsViewModel)DataContext;
                        var current = vm?.FormatOptions?.PrinterName;
                        if (!string.IsNullOrWhiteSpace(current) && list.Contains(current!))
                        {
                            PrinterCombo.SelectedItem = current;
                        }
                        else if (list.Count > 0)
                        {
                            var preferred = list.FirstOrDefault(x => x.IndexOf("Bluebeam", StringComparison.OrdinalIgnoreCase) >= 0)
                                         ?? list.FirstOrDefault(x => x.IndexOf("Adobe", StringComparison.OrdinalIgnoreCase) >= 0)
                                         ?? list.FirstOrDefault(x => x.IndexOf("Microsoft Print to PDF", StringComparison.OrdinalIgnoreCase) >= 0)
                                         ?? list.FirstOrDefault(x => x.IndexOf("PDF", StringComparison.OrdinalIgnoreCase) >= 0)
                                         ?? list[0];
                            PrinterCombo.SelectedItem = preferred;
                            if (vm != null) vm.FormatOptions.PrinterName = preferred;
                        }
                    }
                    catch { }
                }));
            });
        }

        // ── Title bar drag ─────────────────────────────────────────────
        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2)
            {
                WindowState = WindowState == WindowState.Maximized
                    ? WindowState.Normal
                    : WindowState.Maximized;
            }
            else
            {
                DragMove();
            }
        }

        private void MinimizeButton_Click(object sender, RoutedEventArgs e)
            => WindowState = WindowState.Minimized;

        private void MaximizeButton_Click(object sender, RoutedEventArgs e)
            => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

        private void CloseButton_Click(object sender, RoutedEventArgs e)
            => Close();

        // ── Mode clicks (Sheets / Views) ───────────────────────────────
        private void SheetsRadio_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is ProSheetsViewModel vm)
                vm.ShowSheets = true;
        }

        private void ViewsRadio_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is ProSheetsViewModel vm)
                vm.ShowViews = true;
        }

        // ── Tab clicks ────────────────────────────────────────────────
        private void SelectionTab_Click(object sender, RoutedEventArgs e)
            => ((ProSheetsViewModel)DataContext).SelectedTabIndex = 0;

        private void FormatTab_Click(object sender, RoutedEventArgs e)
            => ((ProSheetsViewModel)DataContext).SelectedTabIndex = 1;

        private void CreateTab_Click(object sender, RoutedEventArgs e)
        {
            if (DataContext is not ProSheetsViewModel vm)
                return;

            // If already on the Publishing tab, keep it active
            if (vm.SelectedTabIndex == 2)
                return;

            // If already exporting, simply navigate to the tab to observe progress
            if (vm.IsExporting)
            {
                vm.SelectedTabIndex = 2;
                return;
            }

            // Immediately show CAD warning notice popup
            bool confirmed = ExportWarningDialog.ShowDialog(this);
            if (!confirmed)
            {
                // User clicked Cancel: revert visual selection to previous tab
                if (vm.SelectedTabIndex == 0)
                    NavRadioSelection.IsChecked = true;
                else if (vm.SelectedTabIndex == 1)
                    NavRadioConfiguration.IsChecked = true;
                else
                    NavRadioPublishing.IsChecked = false;

                return;
            }

            // When user clicks Continue, go to the Publishing tab (do not auto-export; user triggers export)
            vm.SelectedTabIndex = 2;
        }

        // ── Save V/S Set popup handlers ──────────────────────────────────
        private void PopupNewSet_Click(object sender, RoutedEventArgs e)
        {
            SaveVSSetToggle.IsChecked = false;
            CreateNewViewSheetSet();
        }

        private void PopupDeleteSet_Click(object sender, RoutedEventArgs e)
        {
            SaveVSSetToggle.IsChecked = false;
            if (DataContext is ProSheetsViewModel vm)
                vm.DeleteSelectedViewSheetSets();
        }

        private void CreateNewViewSheetSet()
        {
            var prompt = new Window
            {
                Title = "New View/Sheet Set",
                Width = 360,
                Height = 170,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                ResizeMode = ResizeMode.NoResize,
                Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x2D, 0x1B, 0x69))
            };

            var stack = new System.Windows.Controls.StackPanel { Margin = new Thickness(18) };
            var label = new System.Windows.Controls.TextBlock
            {
                Text = "Enter View/Sheet Set Name:",
                Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xDD, 0xD6, 0xFE)),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 8)
            };
            var txt = new System.Windows.Controls.TextBox
            {
                Text = "New Set",
                Height = 28,
                FontSize = 12,
                Padding = new Thickness(6, 4, 6, 4),
                VerticalContentAlignment = VerticalAlignment.Center,
                Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x3D, 0x20, 0x8A)),
                Foreground = System.Windows.Media.Brushes.White,
                CaretBrush = System.Windows.Media.Brushes.White,
                BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x7C, 0x3A, 0xED)),
                Margin = new Thickness(0, 0, 0, 14)
            };
            var btn = new System.Windows.Controls.Button
            {
                Content = "OK",
                Width = 80,
                Height = 28,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = System.Windows.Media.Brushes.White,
                Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x7C, 0x3A, 0xED)),
                BorderThickness = new Thickness(0),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                IsDefault = true,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            btn.Click += (_, _) => prompt.DialogResult = true;

            stack.Children.Add(label);
            stack.Children.Add(txt);
            stack.Children.Add(btn);
            prompt.Content = stack;

            if (prompt.ShowDialog() == true && !string.IsNullOrWhiteSpace(txt.Text))
            {
                if (DataContext is ProSheetsViewModel vm)
                {
                    vm.SaveNewViewSheetSet(txt.Text.Trim());
                }
            }
        }

        // ── Printer settings clicks ────────────────────────────────────
        private void PrinterProperties_Click(object sender, RoutedEventArgs e)
        {
            var vm = DataContext as ProSheetsViewModel;
            string? printerName = vm?.FormatOptions?.PrinterName;
            if (string.IsNullOrWhiteSpace(printerName) && PrinterCombo.SelectedItem != null)
                printerName = PrinterCombo.SelectedItem.ToString();

            if (string.IsNullOrWhiteSpace(printerName))
            {
                System.Windows.MessageBox.Show(this, "Please select a printer first.", "ProSheets", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            PrinterHelper.ShowDocumentProperties(hwnd, printerName!);
        }

        private void PrinterAdvanced_Click(object sender, RoutedEventArgs e)
        {
            var vm = DataContext as ProSheetsViewModel;
            string? printerName = vm?.FormatOptions?.PrinterName;
            if (string.IsNullOrWhiteSpace(printerName) && PrinterCombo.SelectedItem != null)
                printerName = PrinterCombo.SelectedItem.ToString();

            if (string.IsNullOrWhiteSpace(printerName))
            {
                System.Windows.MessageBox.Show(this, "Please select a printer first.", "ProSheets", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            PrinterHelper.ShowAdvancedDocumentProperties(hwnd, printerName!);
        }

        // ── Selection helper for Right Click on JobsDataGrid ─────────
        private void JobsDataGrid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            var dep = (DependencyObject)e.OriginalSource;
            while (dep != null && dep is not System.Windows.Controls.DataGridRow)
            {
                dep = System.Windows.Media.VisualTreeHelper.GetParent(dep);
            }
            if (dep is System.Windows.Controls.DataGridRow row)
            {
                if (!row.IsSelected)
                {
                    JobsDataGrid.SelectedItems.Clear();
                    row.IsSelected = true;
                }
            }
        }

        private void JobsDataGrid_ContextMenuOpening(object sender, System.Windows.Controls.ContextMenuEventArgs e)
        {
            var menu = new System.Windows.Controls.ContextMenu();
            menu.Items.Add(BuildPaperSizeMenuItem());
            menu.Items.Add(BuildOrientationMenuItem());
            JobsDataGrid.ContextMenu = menu;
        }

        private System.Windows.Controls.MenuItem BuildPaperSizeMenuItem()
        {
            var root = new System.Windows.Controls.MenuItem
            {
                Header = "Set Paper Size",
                Icon = CreatePaperIcon()
            };

            void ApplySize(string size)
            {
                var selectedJobs = JobsDataGrid.SelectedItems.OfType<Models.ExportJob>().ToList();
                if (DataContext is ProSheetsViewModel vm)
                {
                    vm.SetPaperSize(size, selectedJobs);
                }
            }

            System.Windows.Controls.MenuItem CreateSubGroup(string groupHeader, string[] sizes)
            {
                var groupItem = new System.Windows.Controls.MenuItem
                {
                    Header = groupHeader,
                    Icon = CreatePaperIcon()
                };

                foreach (var size in sizes)
                {
                    var item = new System.Windows.Controls.MenuItem
                    {
                        Header = size,
                        Icon = CreatePaperIcon()
                    };
                    string s = size;
                    item.Click += (_, _) => ApplySize(s);
                    groupItem.Items.Add(item);
                }
                return groupItem;
            }

            root.Items.Add(CreateSubGroup("A", new[] { "A0", "A1", "A2", "A3", "A4", "A5", "A6", "A7", "A8", "A9", "A10" }));
            root.Items.Add(CreateSubGroup("B", new[] { "B0", "B1", "B2", "B3", "B4", "B5" }));
            root.Items.Add(CreateSubGroup("ARCH", new[] { "Arch A", "Arch B", "Arch C", "Arch D", "Arch E", "Arch E1" }));
            root.Items.Add(CreateSubGroup("ANSI", new[] { "ANSI A", "ANSI B", "ANSI C", "ANSI D", "ANSI E" }));
            root.Items.Add(CreateSubGroup("Other", new[] { "Letter", "Legal", "Tabloid", "Ledger", "Custom" }));

            return root;
        }

        private System.Windows.Controls.MenuItem BuildOrientationMenuItem()
        {
            var root = new System.Windows.Controls.MenuItem
            {
                Header = "Set Orientation",
                Icon = CreateLandscapeIcon()
            };

            void ApplyOrientation(string orientation)
            {
                var selectedJobs = JobsDataGrid.SelectedItems.OfType<Models.ExportJob>().ToList();
                if (DataContext is ProSheetsViewModel vm)
                {
                    vm.SetOrientation(orientation, selectedJobs);
                }
            }

            var landscapeItem = new System.Windows.Controls.MenuItem
            {
                Header = "Landscape",
                Icon = CreateLandscapeIcon()
            };
            landscapeItem.Click += (_, _) => ApplyOrientation("Landscape");
            root.Items.Add(landscapeItem);

            var portraitItem = new System.Windows.Controls.MenuItem
            {
                Header = "Portrait",
                Icon = CreatePortraitIcon()
            };
            portraitItem.Click += (_, _) => ApplyOrientation("Portrait");
            root.Items.Add(portraitItem);

            return root;
        }

        // ── Set Paper Size Button Click (matches Image 4) ─────────────
        private void SetPaperSizeButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement btn) return;

            var menu = new System.Windows.Controls.ContextMenu();
            var sizeRoot = BuildPaperSizeMenuItem();
            while (sizeRoot.Items.Count > 0)
            {
                var item = (System.Windows.Controls.Control)sizeRoot.Items[0];
                sizeRoot.Items.RemoveAt(0);
                menu.Items.Add(item);
            }

            menu.PlacementTarget = btn;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        // ── Set Orientation Button Click (matches Image 3) ────────────
        private void SetOrientationButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement btn) return;

            var menu = new System.Windows.Controls.ContextMenu();
            var orientRoot = BuildOrientationMenuItem();
            while (orientRoot.Items.Count > 0)
            {
                var item = (System.Windows.Controls.Control)orientRoot.Items[0];
                orientRoot.Items.RemoveAt(0);
                menu.Items.Add(item);
            }

            menu.PlacementTarget = btn;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        private static System.Windows.UIElement CreatePaperIcon()
        {
            var canvas = new System.Windows.Controls.Canvas { Width = 14, Height = 14 };
            var path = new System.Windows.Shapes.Path
            {
                Data = System.Windows.Media.Geometry.Parse("M2,0 L10,0 L13,3 L13,12 L2,12 Z M0,3 L9,3 L9,14 L0,14 Z"),
                Stroke = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x77, 0x88, 0x99)),
                StrokeThickness = 1,
                Fill = System.Windows.Media.Brushes.Transparent
            };
            canvas.Children.Add(path);
            return canvas;
        }

        private static System.Windows.UIElement CreateLandscapeIcon()
        {
            var canvas = new System.Windows.Controls.Canvas { Width = 14, Height = 14 };
            var rect1 = new System.Windows.Shapes.Rectangle
            {
                Width = 12, Height = 8,
                Stroke = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x77, 0x88, 0x99)),
                StrokeThickness = 1,
                Margin = new Thickness(0, 4, 0, 0)
            };
            var rect2 = new System.Windows.Shapes.Rectangle
            {
                Width = 12, Height = 8,
                Stroke = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x99, 0xAA, 0xBB)),
                StrokeThickness = 1,
                Margin = new Thickness(2, 2, 0, 0)
            };
            canvas.Children.Add(rect2);
            canvas.Children.Add(rect1);
            return canvas;
        }

        private static System.Windows.UIElement CreatePortraitIcon()
        {
            var canvas = new System.Windows.Controls.Canvas { Width = 14, Height = 14 };
            var rect1 = new System.Windows.Shapes.Rectangle
            {
                Width = 8, Height = 12,
                Stroke = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x77, 0x88, 0x99)),
                StrokeThickness = 1,
                Margin = new Thickness(4, 0, 0, 0)
            };
            var rect2 = new System.Windows.Shapes.Rectangle
            {
                Width = 8, Height = 12,
                Stroke = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x99, 0xAA, 0xBB)),
                StrokeThickness = 1,
                Margin = new Thickness(2, 2, 0, 0)
            };
            canvas.Children.Add(rect2);
            canvas.Children.Add(rect1);
            return canvas;
        }

        private void AdvancedOptions_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new AdvancedOptionsWindow
            {
                Owner = this
            };
            dlg.ShowDialog();
        }

        private async void CopyLogButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var vm = DataContext as ProSheetsViewModel;
                string logText = vm?.ExportResult ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(logText))
                {
                    for (int i = 0; i < 5; i++)
                    {
                        try
                        {
                            System.Windows.Clipboard.SetDataObject(logText, true);
                            break;
                        }
                        catch
                        {
                            await System.Threading.Tasks.Task.Delay(50);
                        }
                    }

                    if (CopyLogIcon != null && CopyLogText != null)
                    {
                        CopyLogIcon.Text = "✓";
                        CopyLogText.Text = "Copied!";
                        await System.Threading.Tasks.Task.Delay(1800);
                        CopyLogIcon.Text = "📋";
                        CopyLogText.Text = "Copy Log";
                    }
                }
            }
            catch (System.Exception ex)
            {
                System.Windows.MessageBox.Show($"Failed to copy log: {ex.Message}", "Sheet Flow", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}

