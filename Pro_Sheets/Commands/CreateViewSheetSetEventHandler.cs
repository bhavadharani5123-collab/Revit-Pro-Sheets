using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Pro_Sheets.Models;
using Pro_Sheets.Services;

namespace Pro_Sheets.Commands
{
    public enum ViewSheetSetAction
    {
        Save,
        Delete
    }

    /// <summary>
    /// IExternalEventHandler that creates, overwrites, or deletes View/Sheet Sets in the Revit document.
    /// Must be configured before ExternalEvent.Raise() is called.
    /// </summary>
    public class CreateViewSheetSetEventHandler : IExternalEventHandler
    {
        private Document? _doc;

        // ── Inputs ───────────────────────────────────────────────────────
        public ViewSheetSetAction Action { get; set; } = ViewSheetSetAction.Save;
        public string SetName { get; set; } = string.Empty;
        public List<ElementId> ViewIds { get; set; } = new();
        public ElementId SetIdToDelete { get; set; } = ElementId.InvalidElementId;

        public List<ElementId> SetIdsToDelete { get; set; } = new();

        // ── Callback ─────────────────────────────────────────────────────
        /// <summary>Invoked after transaction completes (success, savedNameOrMessage, error).</summary>
        public Action<bool, string?, string?>? OnCompleted { get; set; }

        public void SetDocument(Document doc) => _doc = doc;

        public void Execute(UIApplication app)
        {
            var doc = _doc ?? app.ActiveUIDocument?.Document;
            if (doc == null) { OnCompleted?.Invoke(false, null, "No document"); return; }

            var service = new RevitSheetService(doc);
            try
            {
                using var tx = new Transaction(doc, "ProSheets — View/Sheet Set");
                tx.Start();

                if (Action == ViewSheetSetAction.Save)
                {
                    var name = service.CreateViewSheetSet(SetName, ViewIds);
                    tx.Commit();
                    OnCompleted?.Invoke(true, name, null);
                }
                else if (Action == ViewSheetSetAction.Delete)
                {
                    bool anyDeleted = false;
                    if (SetIdsToDelete != null && SetIdsToDelete.Count > 0)
                    {
                        foreach (var id in SetIdsToDelete)
                        {
                            if (id != ElementId.InvalidElementId)
                                anyDeleted |= service.DeleteViewSheetSet(id);
                        }
                    }
                    else if (SetIdToDelete != ElementId.InvalidElementId)
                    {
                        anyDeleted = service.DeleteViewSheetSet(SetIdToDelete);
                    }
                    tx.Commit();
                    OnCompleted?.Invoke(anyDeleted, SetName, null);
                }
            }
            catch (Exception ex)
            {
                OnCompleted?.Invoke(false, null, ex.Message);
            }
        }

        public string GetName() => "ProSheets Manage View/Sheet Set";
    }
}
