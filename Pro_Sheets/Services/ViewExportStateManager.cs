using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Pro_Sheets.Models;
using View = Autodesk.Revit.DB.View;

namespace Pro_Sheets.Services
{
    /// <summary>
    /// Manages temporary Revit view configurations for the Sheet Flow export process.
    /// Captures original view states (crop boundaries, reference/work planes, scope boxes),
    /// applies Sheet Flow export options for the duration of the export, and reliably restores the
    /// original Revit view settings upon completion or failure.
    /// </summary>
    public sealed class ViewExportStateManager : IDisposable
    {
        private readonly Document _doc;
        private readonly List<ViewStateSnapshot> _snapshots = new();
        private bool _isApplied;
        private bool _isDisposed;

        private class ViewStateSnapshot
        {
            public ElementId ViewId { get; set; } = ElementId.InvalidElementId;
            public bool HasOriginalCropBoxVisible { get; set; }
            public bool OriginalCropBoxVisible { get; set; }

            // Category hidden states (CategoryId -> original wasHidden)
            public Dictionary<ElementId, bool> CategoryHiddenStates { get; } = new();

            // Category overrides (CategoryId -> original OverrideGraphicSettings)
            public Dictionary<ElementId, OverrideGraphicSettings> CategoryOverrides { get; } = new();
        }

        private ViewExportStateManager(Document doc)
        {
            _doc = doc;
        }

        /// <summary>
        /// Applies temporary export options to a single sheet or view and returns a scope
        /// that automatically restores the original settings when disposed.
        /// </summary>
        public static IDisposable ApplyTemporaryExportSettings(
            Document doc,
            ElementId viewSheetId,
            ExportFormatOptions? options)
        {
            return ApplyTemporaryExportSettings(doc, new[] { viewSheetId }, options);
        }

        /// <summary>
        /// Applies temporary export options to a batch of sheets/views and returns a scope
        /// that automatically restores all original settings when disposed.
        /// </summary>
        public static IDisposable ApplyTemporaryExportSettings(
            Document doc,
            IEnumerable<ElementId> viewSheetIds,
            ExportFormatOptions? options)
        {
            if (doc == null || options == null || viewSheetIds == null)
                return EmptyScope.Instance;

            var manager = new ViewExportStateManager(doc);
            manager.CaptureAndApply(viewSheetIds, options);
            return manager;
        }

        private void CaptureAndApply(IEnumerable<ElementId> viewSheetIds, ExportFormatOptions options)
        {
            var targetViews = ResolveViewsToConfigure(viewSheetIds);
            if (!targetViews.Any()) return;

            var planeCategories = new[]
            {
                BuiltInCategory.OST_CLines
            };

            void ExecuteApply()
            {
                foreach (var view in targetViews)
                {
                    var snapshot = new ViewStateSnapshot { ViewId = view.Id };

                    // 1. Hide crop boundaries (Option 5)
                    if (view is not ViewSheet)
                    {
                        try
                        {
                            snapshot.HasOriginalCropBoxVisible = true;
                            snapshot.OriginalCropBoxVisible = view.CropBoxVisible;

                            if (options.HideCropBoundaries && view.CropBoxVisible)
                            {
                                view.CropBoxVisible = false;
                            }
                        }
                        catch { }
                    }

                    // 2. Hide ref/work planes (Option 2)
                    if (options.HideRefWorkPlanes)
                    {
                        foreach (var builtIn in planeCategories)
                        {
                            try
                            {
                                var cat = Category.GetCategory(_doc, builtIn);
                                if (cat != null && view.CanCategoryBeHidden(cat.Id))
                                {
                                    bool wasHidden = view.GetCategoryHidden(cat.Id);
                                    snapshot.CategoryHiddenStates[cat.Id] = wasHidden;

                                    if (!wasHidden)
                                    {
                                        view.SetCategoryHidden(cat.Id, true);
                                    }
                                }
                            }
                            catch { }
                        }
                    }

                    // 3. Hide scope boxes (Option 4)
                    if (options.HideScopeBoxes)
                    {
                        try
                        {
                            var cat = Category.GetCategory(_doc, BuiltInCategory.OST_VolumeOfInterest);
                            if (cat != null && view.CanCategoryBeHidden(cat.Id))
                            {
                                bool wasHidden = view.GetCategoryHidden(cat.Id);
                                snapshot.CategoryHiddenStates[cat.Id] = wasHidden;

                                if (!wasHidden)
                                {
                                    view.SetCategoryHidden(cat.Id, true);
                                }
                            }
                        }
                        catch { }
                    }

                    _snapshots.Add(snapshot);
                }
            }

            try
            {
                if (!_doc.IsModifiable)
                {
                    using var tx = new Transaction(_doc, "Sheet Flow — Apply Export View Options");
                    tx.Start();
                    ExecuteApply();
                    tx.Commit();
                }
                else
                {
                    ExecuteApply();
                }
                _isApplied = true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine($"[Sheet Flow] Warning applying export view options: {ex.Message}");
            }
        }

        private List<View> ResolveViewsToConfigure(IEnumerable<ElementId> viewSheetIds)
        {
            var result = new HashSet<ElementId>();
            var views = new List<View>();

            foreach (var id in viewSheetIds)
            {
                if (id == null || id == ElementId.InvalidElementId) continue;
                var elem = _doc.GetElement(id);

                if (elem is ViewSheet sheet)
                {
                    if (result.Add(sheet.Id)) views.Add(sheet);

                    // Placed viewports on sheet
                    try
                    {
                        var vpIds = sheet.GetAllViewports();
                        foreach (var vpId in vpIds)
                        {
                            if (_doc.GetElement(vpId) is Viewport vp)
                            {
                                var placedViewId = vp.ViewId;
                                if (placedViewId != null && placedViewId != ElementId.InvalidElementId && result.Add(placedViewId))
                                {
                                    if (_doc.GetElement(placedViewId) is View pv && !pv.IsTemplate && pv.ViewType != ViewType.Schedule)
                                    {
                                        views.Add(pv);
                                    }
                                }
                            }
                        }
                    }
                    catch { }
                }
                else if (elem is View view && !view.IsTemplate && view.ViewType != ViewType.Schedule)
                {
                    if (result.Add(view.Id)) views.Add(view);
                }
            }

            return views;
        }

        /// <summary>
        /// Restores all original Revit view settings that were modified for export.
        /// </summary>
        public void Restore()
        {
            if (!_isApplied || _snapshots.Count == 0) return;
            _isApplied = false;

            void ExecuteRestore()
            {
                foreach (var snapshot in _snapshots)
                {
                    if (_doc.GetElement(snapshot.ViewId) is not View view) continue;

                    // Restore crop boundary visibility
                    if (snapshot.HasOriginalCropBoxVisible && view is not ViewSheet)
                    {
                        try
                        {
                            view.CropBoxVisible = snapshot.OriginalCropBoxVisible;
                        }
                        catch { }
                    }

                    // Restore category hidden states
                    foreach (var kvp in snapshot.CategoryHiddenStates)
                    {
                        try
                        {
                            view.SetCategoryHidden(kvp.Key, kvp.Value);
                        }
                        catch { }
                    }

                    // Restore category graphic overrides
                    foreach (var kvp in snapshot.CategoryOverrides)
                    {
                        try
                        {
                            view.SetCategoryOverrides(kvp.Key, kvp.Value);
                        }
                        catch { }
                    }
                }
            }

            try
            {
                if (!_doc.IsModifiable)
                {
                    using var tx = new Transaction(_doc, "Sheet Flow — Restore Original View Settings");
                    tx.Start();
                    ExecuteRestore();
                    tx.Commit();
                }
                else
                {
                    ExecuteRestore();
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine($"[Sheet Flow] Warning restoring original view settings: {ex.Message}");
            }
        }

        public void Dispose()
        {
            if (_isDisposed) return;
            _isDisposed = true;
            Restore();
        }

        private sealed class EmptyScope : IDisposable
        {
            public static readonly EmptyScope Instance = new();
            public void Dispose() { }
        }
    }
}
