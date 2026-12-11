using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WColor = System.Windows.Media.Color;
using WBrushes = System.Windows.Media.Brushes;
using WGrid = System.Windows.Controls.Grid;
using WButton = System.Windows.Controls.Button;
using WOrientation = System.Windows.Controls.Orientation;
using WCursors = System.Windows.Input.Cursors;
using WFontFamily = System.Windows.Media.FontFamily;

namespace Pro_Sheets.Views
{
    public class ExportWarningDialog : Window
    {
        public bool Confirmed { get; private set; }

        public ExportWarningDialog(Window? owner = null)
        {
            Title = "Sheet Flow — Export Warning";
            Width = 490;
            Height = 330;
            if (owner != null)
            {
                Owner = owner;
                WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            else if (System.Windows.Application.Current?.MainWindow != null)
            {
                Owner = System.Windows.Application.Current.MainWindow;
                WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            else
            {
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }
            ResizeMode = ResizeMode.NoResize;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = false;
            Background = WBrushes.White;
            BorderBrush = new SolidColorBrush(WColor.FromRgb(0x7C, 0x3A, 0xED));
            BorderThickness = new Thickness(1.5);
            FontFamily = new WFontFamily("Segoe UI");

            var mainGrid = new WGrid();
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(46) });
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(60) });

            // ── 1. Header (Lilac / Deep Purple) ──────────────────────────────────
            var header = new Border
            {
                Background = new SolidColorBrush(WColor.FromRgb(0x2D, 0x1B, 0x69)),
                Padding = new Thickness(16, 0, 16, 0)
            };
            header.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };

            var headerStack = new StackPanel
            {
                Orientation = WOrientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };

            var headerIcon = new TextBlock
            {
                Text = "⚠️",
                FontSize = 16,
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center
            };

            var headerTitle = new TextBlock
            {
                Text = "Sheet Flow — CAD Export Notice",
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = WBrushes.White,
                VerticalAlignment = VerticalAlignment.Center
            };

            headerStack.Children.Add(headerIcon);
            headerStack.Children.Add(headerTitle);
            header.Child = headerStack;
            WGrid.SetRow(header, 0);
            mainGrid.Children.Add(header);

            // ── 2. Body Content ──────────────────────────────────────────────────
            var body = new Border
            {
                Padding = new Thickness(22, 16, 22, 12),
                Background = WBrushes.White
            };

            var bodyStack = new StackPanel();

            // Alert banner
            var alertBox = new Border
            {
                Background = new SolidColorBrush(WColor.FromRgb(0xFE, 0xF2, 0xF2)),
                BorderBrush = new SolidColorBrush(WColor.FromRgb(0xFE, 0xCA, 0xCA)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 14)
            };

            var alertBoxStack = new StackPanel();
            var alertHeading = new TextBlock
            {
                Text = "DO NOT TOUCH OR USE CAD FILES DURING EXPORT",
                FontSize = 12.5,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(WColor.FromRgb(0xDC, 0x26, 0x26)),
                Margin = new Thickness(0, 0, 0, 4)
            };
            var alertSub = new TextBlock
            {
                Text = "Background CAD/DWG automation will be actively processing drawing files.",
                FontSize = 11,
                Foreground = new SolidColorBrush(WColor.FromRgb(0x99, 0x1B, 0x1B))
            };
            alertBoxStack.Children.Add(alertHeading);
            alertBoxStack.Children.Add(alertSub);
            alertBox.Child = alertBoxStack;
            bodyStack.Children.Add(alertBox);

            // Bullet points
            void AddBullet(string text)
            {
                var row = new StackPanel
                {
                    Orientation = WOrientation.Horizontal,
                    Margin = new Thickness(0, 0, 0, 7)
                };
                var bulletDot = new TextBlock
                {
                    Text = "•",
                    FontSize = 13,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(WColor.FromRgb(0x7C, 0x3A, 0xED)),
                    Margin = new Thickness(0, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Top
                };
                var bulletText = new TextBlock
                {
                    Text = text,
                    FontSize = 11.5,
                    Foreground = new SolidColorBrush(WColor.FromRgb(0x33, 0x41, 0x55)),
                    TextWrapping = TextWrapping.Wrap,
                    Width = 405
                };
                row.Children.Add(bulletDot);
                row.Children.Add(bulletText);
                bodyStack.Children.Add(row);
            }

            AddBullet("Do not open, edit, or interact with any CAD / DWG files while export is running.");
            AddBullet("Do not switch to AutoCAD or use the Windows clipboard during processing.");
            AddBullet("Touching CAD files during export may corrupt drawings or cause the export to fail.");
            AddBullet("Please wait until all export jobs have finished completely.");

            body.Child = bodyStack;
            WGrid.SetRow(body, 1);
            mainGrid.Children.Add(body);

            // ── 3. Footer Bar with Cancel and Continue to Export ─────────────────
            var footer = new Border
            {
                Background = new SolidColorBrush(WColor.FromRgb(0xF8, 0xFA, 0xFC)),
                BorderBrush = new SolidColorBrush(WColor.FromRgb(0xE2, 0xE8, 0xF0)),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(16, 0, 16, 0)
            };

            var footerDock = new DockPanel { LastChildFill = false };

            var cancelBtn = new WButton
            {
                Content = "Cancel",
                Width = 90,
                Height = 34,
                FontSize = 12,
                FontWeight = FontWeights.Medium,
                Foreground = new SolidColorBrush(WColor.FromRgb(0x47, 0x55, 0x69)),
                Background = new SolidColorBrush(WColor.FromRgb(0xF1, 0xF5, 0xF9)),
                BorderBrush = new SolidColorBrush(WColor.FromRgb(0xCB, 0xD5, 0xE1)),
                BorderThickness = new Thickness(1),
                Cursor = WCursors.Hand,
                IsCancel = true,
                Margin = new Thickness(0, 0, 10, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            cancelBtn.Click += (_, _) =>
            {
                Confirmed = false;
                DialogResult = false;
                Close();
            };

            var continueBtn = new WButton
            {
                Content = "Continue",
                Height = 34,
                Padding = new Thickness(24, 0, 24, 0),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = WBrushes.White,
                Background = new SolidColorBrush(WColor.FromRgb(0x7C, 0x3A, 0xED)),
                BorderThickness = new Thickness(0),
                Cursor = WCursors.Hand,
                IsDefault = true,
                VerticalAlignment = VerticalAlignment.Center
            };
            continueBtn.Click += (_, _) =>
            {
                Confirmed = true;
                DialogResult = true;
                Close();
            };

            DockPanel.SetDock(continueBtn, Dock.Right);
            DockPanel.SetDock(cancelBtn, Dock.Right);
            footerDock.Children.Add(continueBtn);
            footerDock.Children.Add(cancelBtn);

            footer.Child = footerDock;
            WGrid.SetRow(footer, 2);
            mainGrid.Children.Add(footer);

            Content = mainGrid;
        }

        public static bool ShowDialog(Window? owner)
        {
            var dlg = new ExportWarningDialog(owner);
            dlg.ShowDialog();
            return dlg.Confirmed;
        }
    }
}
