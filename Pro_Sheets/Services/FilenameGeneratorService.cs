using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Pro_Sheets.Models;
using View = Autodesk.Revit.DB.View;

namespace Pro_Sheets.Services
{
    public static class FilenameGeneratorService
    {
        private static readonly string[] DefaultSheetParameters = new[]
        {
            "Approved By",
            "Checked By",
            "Current Revision",
            "Current Revision Date",
            "Current Revision Description",
            "Current Revision Issued By",
            "Current Revision Issued To",
            "Dependency",
            "Designed By",
            "Drawn By",
            "Edited by",
            "Referencing Sheet",
            "Scale",
            "Sheet Issue Date",
            "Sheet Name",
            "Sheet Number",
            "View Template",
            "Year (current)",
            "Month (current)",
            "Day (current)",
            "Hour (current)",
            "Minute (current)"
        };

        public static List<string> GetAvailableParameters(Document doc, bool includeProjectInfo)
        {
            var result = new List<string>(DefaultSheetParameters);
            var seen = new HashSet<string>(DefaultSheetParameters, StringComparer.OrdinalIgnoreCase);

            try
            {
                // Inspect first few ViewSheets in the document to detect custom shared/project parameters
                using var collector = new FilteredElementCollector(doc)
                    .OfClass(typeof(ViewSheet))
                    .WhereElementIsNotElementType();

                foreach (Element el in collector)
                {
                    if (el is not ViewSheet sheet) continue;

                    foreach (Parameter p in sheet.Parameters)
                    {
                        if (p.Definition != null && !string.IsNullOrWhiteSpace(p.Definition.Name))
                        {
                            var pName = p.Definition.Name.Trim();
                            if (seen.Add(pName))
                            {
                                result.Add(pName);
                            }
                        }
                    }
                    break; // Sampling one sheet is typically enough for category-bound parameters
                }
            }
            catch { }

            if (includeProjectInfo && doc.ProjectInformation != null)
            {
                try
                {
                    var projParams = new List<string>();
                    foreach (Parameter p in doc.ProjectInformation.Parameters)
                    {
                        if (p.Definition != null && !string.IsNullOrWhiteSpace(p.Definition.Name))
                        {
                            var pName = p.Definition.Name.Trim();
                            if (seen.Add(pName))
                            {
                                projParams.Add(pName);
                            }
                        }
                    }
                    projParams.Sort(StringComparer.OrdinalIgnoreCase);
                    result.AddRange(projParams);
                }
                catch { }
            }

            return result;
        }

        public static string GetParameterValue(Document doc, Element? element, string paramName)
        {
            if (string.IsNullOrWhiteSpace(paramName)) return string.Empty;

            // Date / Time dynamic tokens
            if (string.Equals(paramName, "Year (current)", StringComparison.OrdinalIgnoreCase))
                return DateTime.Now.ToString("yyyy");
            if (string.Equals(paramName, "Month (current)", StringComparison.OrdinalIgnoreCase))
                return DateTime.Now.ToString("MM");
            if (string.Equals(paramName, "Day (current)", StringComparison.OrdinalIgnoreCase))
                return DateTime.Now.ToString("dd");
            if (string.Equals(paramName, "Hour (current)", StringComparison.OrdinalIgnoreCase))
                return DateTime.Now.ToString("HH");
            if (string.Equals(paramName, "Minute (current)", StringComparison.OrdinalIgnoreCase))
                return DateTime.Now.ToString("mm");

            if (element == null) return string.Empty;

            // Built-in / common Sheet & View properties
            if (element is ViewSheet sheet)
            {
                if (string.Equals(paramName, "Sheet Number", StringComparison.OrdinalIgnoreCase))
                    return sheet.SheetNumber ?? string.Empty;
                if (string.Equals(paramName, "Sheet Name", StringComparison.OrdinalIgnoreCase))
                    return sheet.Name ?? string.Empty;
                if (string.Equals(paramName, "Current Revision", StringComparison.OrdinalIgnoreCase))
                    return GetBuiltInParamValue(sheet, BuiltInParameter.SHEET_CURRENT_REVISION);
                if (string.Equals(paramName, "Scale", StringComparison.OrdinalIgnoreCase))
                    return GetBuiltInParamValue(sheet, BuiltInParameter.SHEET_SCALE);
                if (string.Equals(paramName, "Current Revision Date", StringComparison.OrdinalIgnoreCase))
                    return GetBuiltInParamValue(sheet, BuiltInParameter.SHEET_CURRENT_REVISION_DATE);
                if (string.Equals(paramName, "Current Revision Description", StringComparison.OrdinalIgnoreCase))
                    return GetBuiltInParamValue(sheet, BuiltInParameter.SHEET_CURRENT_REVISION_DESCRIPTION);
                if (string.Equals(paramName, "Current Revision Issued By", StringComparison.OrdinalIgnoreCase))
                    return GetBuiltInParamValue(sheet, BuiltInParameter.SHEET_CURRENT_REVISION_ISSUED_BY);
                if (string.Equals(paramName, "Current Revision Issued To", StringComparison.OrdinalIgnoreCase))
                    return GetBuiltInParamValue(sheet, BuiltInParameter.SHEET_CURRENT_REVISION_ISSUED_TO);
                if (string.Equals(paramName, "Sheet Issue Date", StringComparison.OrdinalIgnoreCase))
                    return GetBuiltInParamValue(sheet, BuiltInParameter.SHEET_ISSUE_DATE);
                if (string.Equals(paramName, "Drawn By", StringComparison.OrdinalIgnoreCase))
                    return GetBuiltInParamValue(sheet, BuiltInParameter.SHEET_DRAWN_BY);
                if (string.Equals(paramName, "Designed By", StringComparison.OrdinalIgnoreCase))
                    return GetBuiltInParamValue(sheet, BuiltInParameter.SHEET_DESIGNED_BY);
                if (string.Equals(paramName, "Checked By", StringComparison.OrdinalIgnoreCase))
                    return GetBuiltInParamValue(sheet, BuiltInParameter.SHEET_CHECKED_BY);
                if (string.Equals(paramName, "Approved By", StringComparison.OrdinalIgnoreCase))
                    return GetBuiltInParamValue(sheet, BuiltInParameter.SHEET_APPROVED_BY);
            }
            else if (element is View view)
            {
                if (string.Equals(paramName, "Sheet Name", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(paramName, "View Name", StringComparison.OrdinalIgnoreCase))
                    return view.Name ?? string.Empty;
                if (string.Equals(paramName, "Sheet Number", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(paramName, "View Type", StringComparison.OrdinalIgnoreCase))
                    return view.ViewType.ToString();
            }

            // Lookup on Element (custom, shared, or project parameter)
            try
            {
                var param = element.LookupParameter(paramName);
                if (param != null)
                {
                    var val = FormatParameter(doc, param);
                    if (!string.IsNullOrEmpty(val)) return val;
                }
            }
            catch { }

            // Check Project Information if parameter exists there
            if (doc.ProjectInformation != null)
            {
                try
                {
                    var projParam = doc.ProjectInformation.LookupParameter(paramName);
                    if (projParam != null)
                    {
                        var val = FormatParameter(doc, projParam);
                        if (!string.IsNullOrEmpty(val)) return val;
                    }
                }
                catch { }
            }

            return string.Empty;
        }

        private static string GetBuiltInParamValue(Element element, BuiltInParameter bip)
        {
            try
            {
                var p = element.get_Parameter(bip);
                if (p != null) return FormatParameter(element.Document, p);
            }
            catch { }
            return string.Empty;
        }

        private static string FormatParameter(Document doc, Parameter param)
        {
            if (param == null || !param.HasValue) return string.Empty;

            try
            {
                var strVal = param.AsValueString();
                if (!string.IsNullOrEmpty(strVal)) return strVal;
            }
            catch { }

            return param.StorageType switch
            {
                StorageType.String => param.AsString() ?? string.Empty,
                StorageType.Integer => param.AsInteger().ToString(),
                StorageType.Double => param.AsDouble().ToString("0.##"),
                StorageType.ElementId => doc.GetElement(param.AsElementId())?.Name ?? string.Empty,
                _ => string.Empty
            };
        }

        public static string GenerateFileName(Document doc, Element? element, CustomFilenameTemplate template)
        {
            if (element == null) return string.Empty;
            if (template == null || template.SelectedItems == null || template.SelectedItems.Count == 0)
            {
                if (element is ViewSheet vs)
                    return SanitizeFileName($"{vs.SheetNumber} - {vs.Name}");
                return SanitizeFileName(element.Name);
            }

            var parts = new List<string>();
            var defaultSep = template.UseFieldSeparator ? (template.FieldSeparator ?? string.Empty) : string.Empty;

            var sb = new StringBuilder();
            bool previousWasToken = false;

            foreach (var item in template.SelectedItems)
            {
                if (item.Type == FilenameItemType.CustomSeparator)
                {
                    // Explicit custom separator: output literal separator
                    if (sb.Length > 0 && !string.IsNullOrEmpty(item.Name))
                    {
                        sb.Append(item.Name);
                        previousWasToken = false;
                    }
                }
                else
                {
                    string value = string.Empty;
                    if (item.Type == FilenameItemType.Parameter)
                    {
                        value = GetParameterValue(doc, element, item.Name ?? string.Empty);
                    }
                    else if (item.Type == FilenameItemType.CustomField)
                    {
                        value = item.Name ?? string.Empty;
                    }

                    if (!string.IsNullOrWhiteSpace(value))
                    {
                        value = SanitizeFileNamePart(value.Trim());
                        if (!string.IsNullOrEmpty(value))
                        {
                            if (previousWasToken && !string.IsNullOrEmpty(defaultSep))
                            {
                                sb.Append(defaultSep);
                            }
                            sb.Append(value);
                            previousWasToken = true;
                        }
                    }
                }
            }

            string result = SanitizeFileName(sb.ToString().Trim());
            if (string.IsNullOrWhiteSpace(result))
            {
                if (element is ViewSheet vs)
                    return SanitizeFileName($"{vs.SheetNumber} - {vs.Name}");
                return SanitizeFileName(element.Name);
            }

            return result;
        }

        private static string SanitizeFileNamePart(string name)
        {
            var invalidChars = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(name.Length);
            foreach (var c in name)
            {
                if (!invalidChars.Contains(c) && c != '\r' && c != '\n' && c != '\t')
                    sb.Append(c);
            }
            return sb.ToString().Trim();
        }

        public static string SanitizeFileName(string name)
        {
            if (string.IsNullOrEmpty(name)) return string.Empty;
            var invalidChars = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(name.Length);
            foreach (var c in name)
            {
                if (!invalidChars.Contains(c) && c != '\r' && c != '\n' && c != '\t')
                    sb.Append(c);
                else
                    sb.Append('_');
            }
            // Collapse multiple consecutive spaces or underscores
            string cleaned = sb.ToString();
            while (cleaned.Contains("  ")) cleaned = cleaned.Replace("  ", " ");
            while (cleaned.Contains("__")) cleaned = cleaned.Replace("__", "_");
            return cleaned.Trim(' ', '_', '-');
        }
    }
}
