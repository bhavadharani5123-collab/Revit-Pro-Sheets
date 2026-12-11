using Autodesk.Revit.DB;

namespace Pro_Sheets.Models
{
    /// <summary>
    /// Detects ISO / ANSI paper sizes from ViewSheet title block geometry.
    /// </summary>
    public static class PaperSizeDetector
    {
        private class PaperSize
        {
            public string Name { get; }
            public double WidthMm { get; }
            public double HeightMm { get; }
            public double ToleranceMm { get; }

            public PaperSize(string name, double widthMm, double heightMm, double toleranceMm = 25.0)
            {
                Name = name;
                WidthMm = widthMm;
                HeightMm = heightMm;
                ToleranceMm = toleranceMm;
            }
        }

        private static readonly PaperSize[] KnownSizes =
        {
            new("A0", 1189, 841, 25.0),
            new("A1", 841, 594, 25.0),
            new("A2", 594, 420, 20.0),
            new("A3", 420, 297, 15.0),
            new("A4", 297, 210, 10.0),
            new("A5", 210, 148, 8.0),
            new("Arch E1", 1067, 762, 25.0),
            new("Arch E",  1219, 914, 25.0),
            new("Arch D",   914, 610, 25.0),
            new("Arch C",   610, 457, 20.0),
            new("Arch B",   457, 305, 15.0),
            new("Arch A",   305, 229, 10.0),
            new("ANSI E",  1118, 864, 25.0),
            new("ANSI D",   864, 559, 25.0),
            new("ANSI C",   559, 432, 20.0),
            new("ANSI B",   432, 280, 15.0),
            new("ANSI A",   280, 216, 10.0),
        };

        /// <summary>
        /// Returns (SizeName, "Landscape"/"Portrait") for the given ViewSheet.
        /// Falls back to "Custom" when no match is found.
        /// </summary>
        public static (string size, string orientation) Detect(ViewSheet sheet, Document doc)
        {
            // Collect title block instances placed on this sheet
            using var collector = new FilteredElementCollector(doc, sheet.Id);
            collector.OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType();

            double widthMm = 0;
            double heightMm = 0;

            foreach (Element tb in collector)
            {
                var wParam = tb.get_Parameter(BuiltInParameter.SHEET_WIDTH);
                var hParam = tb.get_Parameter(BuiltInParameter.SHEET_HEIGHT);
                if (wParam == null || hParam == null) continue;

                // Revit stores in internal feet units → convert to mm
                widthMm = UnitUtils.ConvertFromInternalUnits(wParam.AsDouble(), UnitTypeId.Millimeters);
                heightMm = UnitUtils.ConvertFromInternalUnits(hParam.AsDouble(), UnitTypeId.Millimeters);
                break; // Only need first title block
            }

            return MatchDimensions(widthMm, heightMm);
        }

        /// <summary>
        /// Matches width and height in mm against known paper sizes.
        /// </summary>
        public static (string size, string orientation) MatchDimensions(double widthMm, double heightMm)
        {
            if (widthMm <= 0 || heightMm <= 0)
                return ("Custom", "Landscape");

            double longer = Math.Max(widthMm, heightMm);
            double shorter = Math.Min(widthMm, heightMm);
            string orientation = widthMm >= heightMm ? "Landscape" : "Portrait";

            foreach (var ps in KnownSizes)
            {
                double psLonger = Math.Max(ps.WidthMm, ps.HeightMm);
                double psShorter = Math.Min(ps.WidthMm, ps.HeightMm);

                if (Math.Abs(longer - psLonger) <= ps.ToleranceMm &&
                    Math.Abs(shorter - psShorter) <= ps.ToleranceMm)
                {
                    return (ps.Name, orientation);
                }
            }

            // Fallback: match by dimension ranges to nearest standard format
            if (longer >= 1150 && longer <= 1230 && shorter >= 800 && shorter <= 880) return ("A0", orientation);
            if (longer >= 1190 && longer <= 1260 && shorter >= 880 && shorter <= 960) return ("Arch E", orientation);
            if (longer >= 1030 && longer <= 1100 && shorter >= 730 && shorter <= 800) return ("Arch E1", orientation);
            if (longer >= 1080 && longer <= 1150 && shorter >= 830 && shorter <= 900) return ("ANSI E", orientation);
            if (longer >= 800 && longer <= 880 && shorter >= 560 && shorter <= 630) return ("A1", orientation);
            if (longer >= 880 && longer <= 950 && shorter >= 580 && shorter <= 650) return ("Arch D", orientation);
            if (longer >= 830 && longer <= 890 && shorter >= 530 && shorter <= 590) return ("ANSI D", orientation);
            if (longer >= 560 && longer <= 630 && shorter >= 390 && shorter <= 450) return ("A2", orientation);
            if (longer >= 390 && longer <= 450 && shorter >= 270 && shorter <= 330) return ("A3", orientation);
            if (longer >= 270 && longer <= 330 && shorter >= 190 && shorter <= 240) return ("A4", orientation);

            return ($"{(int)longer}x{(int)shorter}", orientation);
        }
    }
}
