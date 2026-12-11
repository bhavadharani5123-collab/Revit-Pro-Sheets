using System.Collections.Generic;
using Autodesk.Revit.DB;
using Pro_Sheets.Models;
using View = Autodesk.Revit.DB.View;

namespace Pro_Sheets.Services
{
    /// <summary>
    /// Queries Revit document for sheets, views, and view/sheet sets.
    /// </summary>
    public class RevitSheetService
    {
        private readonly Document _doc;

        public RevitSheetService(Document doc)
        {
            _doc = doc;
        }

        /// <summary>
        /// Returns all non-template ViewSheets with sheet number, name, revision, paper size, and orientation.
        /// </summary>
        public List<SheetItem> GetSheets()
        {
            var result = new List<SheetItem>();

            // Pre-collect title blocks in one pass for performance
            var titleBlockSizes = new Dictionary<ElementId, (string size, string orientation)>();
            try
            {
                using var tbCollector = new FilteredElementCollector(_doc)
                    .OfCategory(BuiltInCategory.OST_TitleBlocks)
                    .WhereElementIsNotElementType();

                foreach (Element tb in tbCollector)
                {
                    var ownerId = tb.OwnerViewId;
                    if (ownerId == null || ownerId == ElementId.InvalidElementId || titleBlockSizes.ContainsKey(ownerId))
                        continue;

                    var wParam = tb.get_Parameter(BuiltInParameter.SHEET_WIDTH);
                    var hParam = tb.get_Parameter(BuiltInParameter.SHEET_HEIGHT);
                    if (wParam == null || hParam == null) continue;

                    double widthMm = UnitUtils.ConvertFromInternalUnits(wParam.AsDouble(), UnitTypeId.Millimeters);
                    double heightMm = UnitUtils.ConvertFromInternalUnits(hParam.AsDouble(), UnitTypeId.Millimeters);

                    titleBlockSizes[ownerId] = PaperSizeDetector.MatchDimensions(widthMm, heightMm);
                }
            }
            catch { }

            using var collector = new FilteredElementCollector(_doc)
                .OfClass(typeof(ViewSheet))
                .WhereElementIsNotElementType();

            foreach (Element el in collector)
            {
                if (el is not ViewSheet sheet) continue;
                if (sheet.IsTemplate) continue;
                if (!sheet.CanBePrinted) continue;

                string size = "Custom";
                string orientation = "Landscape";
                if (titleBlockSizes.TryGetValue(sheet.Id, out var detected))
                {
                    size = detected.size;
                    orientation = detected.orientation;
                }

                // Get current revision
                string revision = string.Empty;
                try
                {
                    var revParam = sheet.get_Parameter(BuiltInParameter.SHEET_CURRENT_REVISION);
                    revision = revParam?.AsString() ?? string.Empty;
                }
                catch { }

                result.Add(new SheetItem
                {
                    Id = sheet.Id,
                    IsSheet = true,
                    Number = sheet.SheetNumber,
                    Name = sheet.Name,
                    Revision = revision,
                    Size = size,
                    Orientation = orientation,
                });
            }

            result.Sort((a, b) => string.Compare(a.Number, b.Number, StringComparison.OrdinalIgnoreCase));
            return result;
        }

        /// <summary>
        /// Returns printable non-template views (Floor Plans, Elevations, Sections, 3D, Details).
        /// </summary>
        public List<SheetItem> GetViews()
        {
            var result = new List<SheetItem>();

            var printableTypes = new HashSet<ViewType>
            {
                ViewType.FloorPlan,
                ViewType.CeilingPlan,
                ViewType.Elevation,
                ViewType.Section,
                ViewType.Detail,
                ViewType.ThreeD,
                ViewType.AreaPlan,
                ViewType.EngineeringPlan,
                ViewType.DraftingView,
            };

            using var collector = new FilteredElementCollector(_doc)
                .OfClass(typeof(View))
                .WhereElementIsNotElementType();

            foreach (Element el in collector)
            {
                if (el is not View view) continue;
                if (view.IsTemplate) continue;
                if (!printableTypes.Contains(view.ViewType)) continue;
                if (!view.CanBePrinted) continue;

                result.Add(new SheetItem
                {
                    Id = view.Id,
                    IsSheet = false,
                    Number = view.ViewType.ToString(),
                    Name = view.Name,
                    Size = string.Empty,
                    Orientation = string.Empty,
                });
            }

            result.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return result;
        }

        /// <summary>
        /// Returns all saved View/Sheet Sets in the document.
        /// </summary>
        public List<ViewSheetSetItem> GetViewSheetSets()
        {
            var result = new List<ViewSheetSetItem>();

            using var collector = new FilteredElementCollector(_doc)
                .OfClass(typeof(ViewSheetSet))
                .WhereElementIsNotElementType();

            foreach (Element el in collector)
            {
                if (el is not ViewSheetSet vss) continue;
                result.Add(new ViewSheetSetItem
                {
                    Id = vss.Id,
                    Name = vss.Name,
                });
            }

            result.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return result;
        }

        /// <summary>
        /// Returns the ElementIds of all views/sheets in the given ViewSheetSet.
        /// </summary>
        public HashSet<ElementId> GetViewIdsInSet(ElementId setId)
        {
            var ids = new HashSet<ElementId>();
            if (setId == null || setId == ElementId.InvalidElementId) return ids;

            if (_doc.GetElement(setId) is ViewSheetSet vss)
            {
                foreach (View v in vss.Views)
                    ids.Add(v.Id);
            }
            return ids;
        }

        /// <summary>
        /// Creates (or overwrites) a named ViewSheetSet from the given view ElementIds.
        /// Must be called inside a Revit transaction.
        /// </summary>
        public string CreateViewSheetSet(string name, List<ElementId> viewIds)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Name required");

            // Build the view collection
            var viewSet = new ViewSet();
            foreach (var id in viewIds)
            {
                if (_doc.GetElement(id) is View v)
                    viewSet.Insert(v);
            }

            if (viewSet.IsEmpty)
                throw new InvalidOperationException("No valid views to save.");

            var pm  = _doc.PrintManager;
            pm.PrintRange = PrintRange.Select;
            try { pm.Apply(); } catch { }

            var vss = pm.ViewSheetSetting;

            // If a set with this name already exists, delete it first
            using var existing = new FilteredElementCollector(_doc)
                .OfClass(typeof(ViewSheetSet))
                .WhereElementIsNotElementType();
            foreach (Element el in existing)
            {
                if (el is ViewSheetSet old && string.Equals(old.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    _doc.Delete(old.Id);
                    break;
                }
            }

            try
            {
                vss.CurrentViewSheetSet = vss.InSession;
                vss.CurrentViewSheetSet.Views = viewSet;
                vss.SaveAs(name);
            }
            catch
            {
                try
                {
                    vss.CurrentViewSheetSet.Views = viewSet;
                    vss.SaveAs(name);
                }
                catch
                {
                    vss.Save();
                }
            }

            return name;
        }

        /// <summary>
        /// Deletes a ViewSheetSet by its ElementId. Must be inside a transaction.
        /// </summary>
        public bool DeleteViewSheetSet(ElementId setId)
        {
            if (setId == null || setId == ElementId.InvalidElementId) return false;
            try
            {
                _doc.Delete(setId);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
