using System.Collections.Generic;
using System.Linq;
using Pro_Sheets.Models;

namespace Pro_Sheets.Services
{
    /// <summary>
    /// Builder service that generates the exact queue of ExportJobs from user selection and format options.
    /// Ensures that DWG exports create exactly ONE job per selected sheet/view (incorporating all geometry,
    /// text, and sheet images inside that single DWG output).
    /// </summary>
    public static class ExportJobBuilder
    {
        public static List<ExportJob> BuildJobs(
            IEnumerable<SheetItem> selectedItems,
            ExportFormatOptions options)
        {
            var jobs = new List<ExportJob>();
            var itemsList = selectedItems.ToList();
            if (!itemsList.Any()) return jobs;

            var all = itemsList;

            // ── DWG ──
            if (options.ExportDwg)
            {
                var dwgSettings = options.ToDwgExportSettings();

                foreach (var item in all)
                {
                    jobs.Add(new ExportJob
                    {
                        ViewSheetId    = item.Id,
                        IsSheet        = item.IsSheet,
                        SheetNumber    = item.Number,
                        SheetName      = item.Name,
                        CustomFilename = item.CustomFileName,
                        Format         = ExportFormat.Dwg,
                        DwgSettings    = dwgSettings,
                        Size           = item.Size,
                        Orientation    = item.Orientation,
                        Status         = ExportStatus.Pending
                    });
                }
            }

            // ── PDF ──
            if (options.ExportPdf)
            {
                foreach (var item in all)
                {
                    jobs.Add(new ExportJob
                    {
                        ViewSheetId    = item.Id,
                        IsSheet        = item.IsSheet,
                        SheetNumber    = item.Number,
                        SheetName      = item.Name,
                        CustomFilename = item.CustomFileName,
                        Format         = ExportFormat.Pdf,
                        Size           = item.Size,
                        Orientation    = item.Orientation,
                        Status         = ExportStatus.Pending
                    });
                }
            }

            // ── DGN ──
            if (options.ExportDgn)
            {
                foreach (var item in all)
                {
                    jobs.Add(new ExportJob
                    {
                        ViewSheetId    = item.Id,
                        IsSheet        = item.IsSheet,
                        SheetNumber    = item.Number,
                        SheetName      = item.Name,
                        CustomFilename = item.CustomFileName,
                        Format         = ExportFormat.Dgn,
                        Size           = item.Size,
                        Orientation    = item.Orientation,
                        Status         = ExportStatus.Pending
                    });
                }
            }

            // ── DWF ──
            if (options.ExportDwf)
            {
                foreach (var item in all)
                {
                    jobs.Add(new ExportJob
                    {
                        ViewSheetId    = item.Id,
                        IsSheet        = item.IsSheet,
                        SheetNumber    = item.Number,
                        SheetName      = item.Name,
                        CustomFilename = item.CustomFileName,
                        Format         = ExportFormat.Dwf,
                        Size           = item.Size,
                        Orientation    = item.Orientation,
                        Status         = ExportStatus.Pending
                    });
                }
            }

            // ── NWC (Model Level) ──
            if (options.ExportNwc)
            {
                jobs.Add(new ExportJob
                {
                    Format         = ExportFormat.Nwc,
                    SheetNumber    = "Model",
                    SheetName      = "Navisworks NWC Export",
                    CustomFilename = string.Empty,
                    Size           = "-",
                    Orientation    = "-",
                    Status         = ExportStatus.Pending
                });
            }

            // ── IFC (Model Level) ──
            if (options.ExportIfc)
            {
                jobs.Add(new ExportJob
                {
                    Format         = ExportFormat.Ifc,
                    SheetNumber    = "Model",
                    SheetName      = "IFC Export",
                    CustomFilename = string.Empty,
                    Size           = "-",
                    Orientation    = "-",
                    Status         = ExportStatus.Pending
                });
            }

            return jobs;
        }
    }
}
