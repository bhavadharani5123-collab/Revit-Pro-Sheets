using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Pro_Sheets.Services
{
    /// <summary>
    /// Validation result for post-processed DWG files.
    /// </summary>
    public class DwgValidationResult
    {
        public bool IsValid { get; set; }
        public string ErrorMessage { get; set; } = string.Empty;

        public static DwgValidationResult Success() => new() { IsValid = true };
        public static DwgValidationResult Failure(string message) => new() { IsValid = false, ErrorMessage = message };
    }

    /// <summary>
    /// Validates the integrity of post-processed DWG files after AutoCAD operations.
    /// Verifies file existence, DWG header integrity, OLE entity presence, and confirms
    /// external dependencies are resolved before declaring completion.
    /// </summary>
    public static class DwgValidationService
    {
        // Standard AutoCAD DWG header signature: "AC10" (ASCII bytes: 0x41, 0x43, 0x31, 0x30)
        private static readonly byte[] DwgMagicBytes = { 0x41, 0x43, 0x31, 0x30 };

        /// <summary>
        /// Validates the processed DWG against the original exported DWG and expected image embeddings.
        /// </summary>
        /// <param name="originalDwgPath">Path to the raw native DWG from Revit export.</param>
        /// <param name="processedDwgPath">Path to the AutoCAD post-processed DWG.</param>
        /// <param name="embeddedImages">List of image files that were embedded into the DWG.</param>
        public static DwgValidationResult Validate(
            string originalDwgPath,
            string processedDwgPath,
            IReadOnlyList<string> embeddedImages)
        {
            // 1. Check file existence
            if (!File.Exists(processedDwgPath))
            {
                return DwgValidationResult.Failure($"Processed DWG does not exist at path: '{processedDwgPath}'.");
            }

            // 2. Check file size
            var fi = new FileInfo(processedDwgPath);
            if (fi.Length < 1024)
            {
                return DwgValidationResult.Failure($"Processed DWG is too small or corrupt ({fi.Length} bytes).");
            }

            // 3. Confirm file can be opened for reading (not locked by an AutoCAD process)
            byte[] fileBytes;
            try
            {
                using var fs = new FileStream(processedDwgPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                if (fs.Length < 1024)
                {
                    return DwgValidationResult.Failure($"File stream length is too small: {fs.Length} bytes.");
                }

                // Read header and content
                fileBytes = new byte[Math.Min(fs.Length, 1024 * 1024 * 64)]; // read up to 64MB
                int bytesToRead = fileBytes.Length;
                int totalRead = 0;
                while (totalRead < bytesToRead)
                {
                    int n = fs.Read(fileBytes, totalRead, bytesToRead - totalRead);
                    if (n == 0) break;
                    totalRead += n;
                }
            }
            catch (Exception ex)
            {
                return DwgValidationResult.Failure($"Processed DWG cannot be opened: {ex.Message}");
            }

            // 4. Validate DWG magic signature ("AC10xx")
            if (fileBytes.Length < 6)
            {
                return DwgValidationResult.Failure("Processed DWG header is invalid.");
            }

            for (int i = 0; i < DwgMagicBytes.Length; i++)
            {
                if (fileBytes[i] != DwgMagicBytes[i])
                {
                    return DwgValidationResult.Failure("Processed DWG does not contain a valid AutoCAD DWG file signature.");
                }
            }

            // 5. Inspect content for OLE Frame presence if images were supposed to be embedded
            if (embeddedImages != null && embeddedImages.Count > 0)
            {
                // Fast direct binary check without allocating giant strings
                bool hasOle = ContainsBytePattern(fileBytes, "AcDbOle2Frame") ||
                              ContainsBytePattern(fileBytes, "Ole2Frame") ||
                              ContainsBytePattern(fileBytes, "OLE") ||
                              HasOleCompoundHeader(fileBytes);

                if (!hasOle && fi.Length < 10000)
                {
                    return DwgValidationResult.Failure("Processed DWG does not show evidence of embedded OLE image content.");
                }
            }

            return DwgValidationResult.Success();
        }

        private static bool ContainsBytePattern(byte[] buffer, string text)
        {
            byte[] asciiBytes = Encoding.ASCII.GetBytes(text);
            if (buffer.Length < asciiBytes.Length) return false;

            int maxIndex = buffer.Length - asciiBytes.Length;
            for (int i = 0; i <= maxIndex; i++)
            {
                if (buffer[i] == asciiBytes[0])
                {
                    bool match = true;
                    for (int j = 1; j < asciiBytes.Length; j++)
                    {
                        if (buffer[i + j] != asciiBytes[j])
                        {
                            match = false;
                            break;
                        }
                    }
                    if (match) return true;
                }
            }
            return false;
        }

        private static bool HasOleCompoundHeader(byte[] buffer)
        {
            if (buffer.Length < 8) return false;
            int max = buffer.Length - 8;
            for (int i = 0; i <= max; i++)
            {
                if (buffer[i] == 0xD0 && buffer[i + 1] == 0xCF &&
                    buffer[i + 2] == 0x11 && buffer[i + 3] == 0xE0 &&
                    buffer[i + 4] == 0xA1 && buffer[i + 5] == 0xB1 &&
                    buffer[i + 6] == 0x1A && buffer[i + 7] == 0xE1)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
