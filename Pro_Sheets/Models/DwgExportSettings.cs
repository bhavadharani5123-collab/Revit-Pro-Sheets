namespace Pro_Sheets.Models
{
    /// <summary>
    /// Configuration settings for exporting Revit sheets/views to DWG.
    /// Encapsulates the selected Revit DWG export setup, external reference behavior,
    /// image embedding (OLE binding), and PCP file cleanup.
    /// </summary>
    public class DwgExportSettings
    {
        /// <summary>
        /// Name of the Revit DWG/DXF export setup (e.g. from ExportDWGSettings).
        /// If empty or "In-Session Setup", default in-session options are used.
        /// </summary>
        public string ExportSetupName { get; set; } = string.Empty;

        /// <summary>
        /// When true, views on sheets and links are exported as external references (DWGExportOptions.MergedViews = false).
        /// When false, views are merged into a single DWG (DWGExportOptions.MergedViews = true).
        /// </summary>
        public bool ExportViewsAndLinksAsExternalReferences { get; set; }

        /// <summary>
        /// When true, images placed on sheets are bound into the DWG file rather than remaining loose files.
        /// Note: Requires AutoCAD 2026 (or higher) capability.
        /// </summary>
        public bool BindImagesAsOle { get; set; } = false;

        /// <summary>
        /// When true, temporary/auxiliary .pcp plot configuration files generated during export are cleaned up.
        /// </summary>
        public bool CleanPcpFilesAfterExport { get; set; } = true;
    }
}
