namespace Pro_Sheets.Models
{
    /// <summary>
    /// Supported export formats in ProSheets.
    /// Notice: Loose image formats (JPG/PNG) are not standalone export jobs when DWG/PDF are exported;
    /// images placed on sheets are exported as part of the sheet's output file.
    /// </summary>
    public enum ExportFormat
    {
        Pdf,
        Dwg,
        Dgn,
        Dwf,
        Nwc,
        Ifc
    }
}
