using System;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Pro_Sheets.ViewModels;
using Pro_Sheets.Views;

namespace Pro_Sheets.Commands
{
    /// <summary>
    ///     External command entry point — launches the ProSheets dialog as a modeless window.
    ///     Uses native Autodesk Revit API IExternalCommand.
    /// </summary>
    [UsedImplicitly]
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class StartupCommand : IExternalCommand
    {
        private static ProSheetsWindow? _window;
        private static ExternalEvent? _externalEvent;
        private static ExportExternalEventHandler? _handler;
        private static ExternalEvent? _setExternalEvent;
        private static CreateViewSheetSetEventHandler? _setHandler;

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            try
            {
                Application.EnsureAssemblyResolver();

                // If window is already open, bring it to front
                if (_window != null && _window.IsLoaded)
                {
                    _window.Activate();
                    if (_window.WindowState == System.Windows.WindowState.Minimized)
                        _window.WindowState = System.Windows.WindowState.Normal;
                    return Result.Succeeded;
                }

                var uiApp = commandData.Application;
                var uiDoc = uiApp?.ActiveUIDocument;
                if (uiApp == null || uiDoc == null || uiDoc.Document == null)
                {
                    Autodesk.Revit.UI.TaskDialog.Show("Sheet Flow", "No active Revit document found. Please open a project first.");
                    return Result.Cancelled;
                }

                var doc = uiDoc.Document;

                // Create handlers and ExternalEvents on Revit's main UI thread
                _handler = new ExportExternalEventHandler();
                _handler.SetDocument(doc);
                _externalEvent = ExternalEvent.Create(_handler);

                _setHandler = new CreateViewSheetSetEventHandler();
                _setHandler.SetDocument(doc);
                _setExternalEvent = ExternalEvent.Create(_setHandler);

                var vm = new ProSheetsViewModel(doc, _handler, _externalEvent, _setHandler, _setExternalEvent, uiApp.MainWindowHandle);
                _window = new ProSheetsWindow(vm);

                // Set Revit main window as owner so ProSheets stays on top and minimizes with Revit
                try
                {
                    IntPtr hwnd = uiApp.MainWindowHandle;
                    if (hwnd != IntPtr.Zero)
                    {
                        var helper = new WindowInteropHelper(_window);
                        helper.Owner = hwnd;
                    }
                }
                catch
                {
                    try { _window.Owner = System.Windows.Application.Current?.MainWindow; } catch { }
                }

                _window.Closed += (s, e) =>
                {
                    // Do not call .Dispose() on Revit ExternalEvents as Revit's internal message pump
                    // still tracks them; calling Dispose causes native memory corruption when reopening.
                    _externalEvent = null;
                    _handler = null;
                    _setExternalEvent = null;
                    _setHandler = null;
                    _window = null;
                };

                // Show modeless so Revit returns to Idle state, allowing ExternalEvents to be accepted
                _window.Show();
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                Application.LogFatalCrash("StartupCommand.Execute", ex);
                message = ex.Message;
                Autodesk.Revit.UI.TaskDialog.Show("Sheet Flow Error", "Failed to launch Sheet Flow: " + ex.Message);
                return Result.Failed;
            }
        }
    }
}