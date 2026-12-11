using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.UI;
using Pro_Sheets.Models;
using Pro_Sheets.Services;

namespace Pro_Sheets.Commands
{
    /// <summary>
    /// IExternalEventHandler that runs the actual Revit API export on Revit's main thread.
    /// </summary>
    public class ExportExternalEventHandler : IExternalEventHandler
    {
        // Configure these before calling ExternalEvent.Raise()
        public List<SheetItem>? Items { get; set; }
        public List<ExportJob>? Jobs { get; set; }
        public string OutputFolder { get; set; } = string.Empty;
        public bool SplitByFormat { get; set; }
        public ExportFormatOptions? FormatOptions { get; set; }
        public IProgress<(string format, string sheetNumber, int percent, ExportStatus status)>? Progress { get; set; }

        /// <summary>
        /// Called on the UI thread after all export jobs have finished (success or failure).
        /// Guarantees FinalizeExport() fires even if the last progress report is missed.
        /// </summary>
        public Action? OnCompleted { get; set; }

        private Autodesk.Revit.DB.Document? _doc;

        public void SetDocument(Autodesk.Revit.DB.Document doc) => _doc = doc;

        public bool IsExecuting { get; private set; }

        public void Execute(UIApplication app)
        {
            IsExecuting = true;
            try
            {
                var doc = app.ActiveUIDocument?.Document ?? _doc;
                if (doc == null)
                {
                    System.Diagnostics.Trace.WriteLine("[ProSheets Export] Execute: no active document found.");
                    Progress?.Report(("", "No active Revit document found.", 100, ExportStatus.Failed));
                    return;
                }

                if (FormatOptions == null)
                {
                    System.Diagnostics.Trace.WriteLine("[ProSheets Export] Execute: FormatOptions is null.");
                    Progress?.Report(("", "No format options specified.", 100, ExportStatus.Failed));
                    return;
                }

                var service = new RevitExportService(doc);

                if (Jobs != null && Jobs.Count > 0)
                {
                    service.ExportJobs(Jobs, OutputFolder, FormatOptions, Progress, SplitByFormat);
                }
                else if (Items != null && Items.Count > 0)
                {
                    service.ExportSheets(Items, OutputFolder, FormatOptions, Progress, SplitByFormat);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine($"[ProSheets Export] Execute unhandled exception: {ex}");
                // Mark all unfinished jobs as failed so the ViewModel can finalize correctly.
                if (Jobs != null)
                {
                    foreach (var job in Jobs.Where(j =>
                        j.Status != ExportStatus.Done && j.Status != ExportStatus.Failed))
                    {
                        job.Status = ExportStatus.Failed;
                        job.WarningMessage = $"Unhandled export exception: {ex.Message}";
                        job.AddLog($"Unhandled export exception: {ex}");
                        Progress?.Report((job.FormatTag, job.SheetNumber, 100, ExportStatus.Failed));
                    }
                }
                else
                {
                    Progress?.Report(("", ex.Message, 100, ExportStatus.Failed));
                }
            }
            finally
            {
                IsExecuting = false;
                // Unconditionally notify the ViewModel that execution has finished.
                // This is the safety net that ensures FinalizeExport() always runs.
                OnCompleted?.Invoke();
            }
        }

        public string GetName() => "ProSheets Export";
    }
}
