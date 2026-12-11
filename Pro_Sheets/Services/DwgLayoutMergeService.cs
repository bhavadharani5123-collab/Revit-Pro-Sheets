using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace Pro_Sheets.Services
{
    /// <summary>
    /// Merges multiple individual DWG sheet drawings into a single master DWG file
    /// where each sheet appears as a distinct Paper Space layout tab.
    /// Uses AutoCAD's headless accoreconsole engine as the primary method, with
    /// AutoCAD COM Automation as an automated fallback.
    /// </summary>
    public static class DwgLayoutMergeService
    {
        /// <summary>
        /// Combines the provided DWG drawings into <paramref name="combinedDwgPath"/>,
        /// creating one Paper Space layout tab per sheet drawing.
        /// </summary>
        /// <param name="stagedDwgPaths">List of individual sheet DWG files to combine.</param>
        /// <param name="combinedDwgPath">Target path for the merged DWG file.</param>
        /// <param name="preservedLayoutNames">Names of layouts that should never be deleted (e.g. sheet numbers/names).</param>
        /// <param name="logger">Optional logging callback.</param>
        /// <returns>True if the combined DWG was successfully created; otherwise false.</returns>
        public static bool MergeDwgsIntoSingleFile(
            IList<string> stagedDwgPaths,
            string combinedDwgPath,
            IEnumerable<string>? preservedLayoutNames = null,
            Action<string>? logger = null)
        {
            if (stagedDwgPaths == null || stagedDwgPaths.Count == 0)
            {
                logger?.Invoke("No DWG files to merge.");
                return false;
            }

            // Only existing DWG files with non-zero size
            var validDwgs = stagedDwgPaths
                .Where(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p) && new FileInfo(p).Length > 0)
                .ToList();

            if (validDwgs.Count == 0)
            {
                logger?.Invoke("None of the staged DWG files exist or are non-empty.");
                return false;
            }

            string? targetDir = Path.GetDirectoryName(combinedDwgPath);
            if (!string.IsNullOrEmpty(targetDir))
            {
                Directory.CreateDirectory(targetDir);
            }

            // If only 1 DWG, simply copy it to destination
            if (validDwgs.Count == 1)
            {
                try
                {
                    File.Copy(validDwgs[0], combinedDwgPath, true);
                    logger?.Invoke($"Single DWG copied to combined file: {Path.GetFileName(combinedDwgPath)}");
                    return true;
                }
                catch (Exception ex)
                {
                    logger?.Invoke($"Failed to copy single DWG to destination: {ex.Message}");
                    return false;
                }
            }

            // More than 1 DWG: Initialize combined file from the first sheet
            try
            {
                if (File.Exists(combinedDwgPath))
                {
                    try { File.Delete(combinedDwgPath); } catch { }
                }
                File.Copy(validDwgs[0], combinedDwgPath, true);
            }
            catch (Exception ex)
            {
                logger?.Invoke($"Failed to initialize combined DWG base file: {ex.Message}");
                return false;
            }

            var remainingDwgs = validDwgs.Skip(1).ToList();
            var preserved = new HashSet<string>(preservedLayoutNames ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);

            logger?.Invoke($"Merging {remainingDwgs.Count} sheet layout(s) into master DWG: {Path.GetFileName(combinedDwgPath)}");

            // Method 1: Try AutoCAD COM Automation (gives full ActiveX control to rename layouts sequentially to Layout1, Layout2...)
            if (AutoCadAvailabilityService.IsAvailable(out _, out string progId))
            {
                logger?.Invoke("Attempting layout merge and sequential naming via AutoCAD COM automation…");
                if (MergeViaCom(progId, combinedDwgPath, remainingDwgs, logger))
                {
                    logger?.Invoke($"Successfully combined and renamed all {validDwgs.Count} sheet layouts (Layout1, Layout2, …) via AutoCAD COM.");
                    return true;
                }
                logger?.Invoke("AutoCAD COM merge did not succeed; falling back to headless console.");
            }

            // Method 2: Try headless accoreconsole as fallback
            string? accorePath = AutoCadAvailabilityService.GetAcCoreConsolePath();
            if (!string.IsNullOrEmpty(accorePath) && File.Exists(accorePath))
            {
                logger?.Invoke($"Attempting merge via headless AutoCAD console: {accorePath}");
                if (MergeViaAcCoreConsole(accorePath!, combinedDwgPath, remainingDwgs, preserved, logger))
                {
                    logger?.Invoke($"Successfully combined all {validDwgs.Count} sheets into single DWG via AutoCAD console.");
                    return true;
                }
            }

            logger?.Invoke("AutoCAD layout merge could not be completed.");
            return false;
        }

        private static bool MergeViaCom(
            string progId,
            string combinedDwgPath,
            IList<string> dwgsToImport,
            Action<string>? logger)
        {
            dynamic? acadApp = null;
            dynamic? doc = null;
            bool startedNew = false;

            try
            {
                Type? acadType = Type.GetTypeFromProgID(progId) ?? Type.GetTypeFromProgID("AutoCAD.Application");
                if (acadType == null) return false;

                acadApp = Activator.CreateInstance(acadType);
                startedNew = true;

                if (acadApp == null) return false;

                try { acadApp.Visible = false; } catch { }

                doc = acadApp.Documents.Open(combinedDwgPath, false);
                if (doc == null) return false;

                try { doc.SetVariable("FILEDIA", 0); } catch { }
                try { doc.SetVariable("CMDDIA", 0); } catch { }

                // Step 1: Prepare the base file
                // Delete the default empty "Layout2" and rename the first paper-space layout to "Layout1".
                try
                {
                    for (int i = doc.Layouts.Count - 1; i >= 0; i--)
                    {
                        try
                        {
                            dynamic l = doc.Layouts.Item(i);
                            string lName = (string)l.Name;
                            if (lName.Equals("Layout2", StringComparison.OrdinalIgnoreCase))
                                try { l.Delete(); } catch { }
                        }
                        catch { }
                    }

                    for (int i = 0; i < doc.Layouts.Count; i++)
                    {
                        try
                        {
                            dynamic l = doc.Layouts.Item(i);
                            string lName = (string)l.Name;
                            if (!lName.Equals("Model", StringComparison.OrdinalIgnoreCase))
                            {
                                if (!lName.Equals("Layout1", StringComparison.OrdinalIgnoreCase))
                                    l.Name = "Layout1";
                                try { l.TabOrder = 1; } catch { }
                                break;
                            }
                        }
                        catch { }
                    }
                }
                catch (Exception ex)
                {
                    logger?.Invoke($"Warning setting up base layout: {ex.Message}");
                }

                // Step 2: Import each additional sheet DWG.
                // For each source DWG: snapshot layout names, run -LAYOUT T to import,
                // identify newly imported layouts, rename them to temp names,
                // and delete all but the primary (highest entity count = sheet content).
                int sheetCount = 1; // first sheet is already Layout1
                foreach (var dwg in dwgsToImport)
                {
                    // Snapshot all existing layout names BEFORE the import
                    var existingNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < doc.Layouts.Count; i++)
                        try { existingNames.Add((string)doc.Layouts.Item(i).Name); } catch { }

                    string safePath = dwg.Replace('\\', '/');
                    doc.SendCommand($"-LAYOUT\nT\n\"{safePath}\"\n*\n");
                    WaitForIdle(doc);

                    // Collect all newly imported layouts with entity counts
                    var newlyAdded = new List<(dynamic Layout, int EntityCount)>();
                    for (int i = 0; i < doc.Layouts.Count; i++)
                    {
                        try
                        {
                            dynamic l = doc.Layouts.Item(i);
                            string lName = (string)l.Name;
                            if (!lName.Equals("Model", StringComparison.OrdinalIgnoreCase) &&
                                !existingNames.Contains(lName))
                            {
                                int cnt = 0;
                                try { cnt = (int)l.Block.Count; } catch { }
                                newlyAdded.Add((l, cnt));
                            }
                        }
                        catch { }
                    }

                    if (newlyAdded.Count == 0)
                    {
                        logger?.Invoke($"Warning: No new layout detected when importing {Path.GetFileName(dwg)}.");
                        sheetCount++;
                        continue;
                    }

                    // Sort by entity count descending: layout with most content is the sheet
                    var sorted = newlyAdded.OrderByDescending(x => x.EntityCount).ToList();

                    // Rename ALL newly imported layouts to temp names first (avoids collisions)
                    for (int k = 0; k < sorted.Count; k++)
                        try { sorted[k].Layout.Name = $"_PSTemp_{sheetCount}_{k}_{Guid.NewGuid():N}"; } catch { }

                    // Delete non-primary layouts (empty defaults that came along for the ride)
                    for (int k = 1; k < sorted.Count; k++)
                        try { sorted[k].Layout.Delete(); } catch { }

                    // Primary layout will get its final name in Step 3
                    sheetCount++;
                }

                // Step 3: Two-pass final rename — collision-free Layout1, Layout2, ...
                // Pass 1: rename all paper-space layouts to guaranteed-unique temp names.
                // Pass 2: rename them to Layout1, Layout2, ... in TabOrder sequence.
                try
                {
                    var paperLayouts = new List<(dynamic Layout, int TabOrder)>();
                    for (int i = 0; i < doc.Layouts.Count; i++)
                    {
                        try
                        {
                            dynamic l = doc.Layouts.Item(i);
                            if (!((string)l.Name).Equals("Model", StringComparison.OrdinalIgnoreCase))
                            {
                                int tabOrder = 0;
                                try { tabOrder = (int)l.TabOrder; } catch { }
                                paperLayouts.Add((l, tabOrder));
                            }
                        }
                        catch { }
                    }

                    paperLayouts = paperLayouts.OrderBy(x => x.TabOrder).ToList();

                    // Pass 1: all to unique temp names
                    for (int idx = 0; idx < paperLayouts.Count; idx++)
                        try { paperLayouts[idx].Layout.Name = $"_ProSheetsRename_{idx}"; } catch { }

                    // Pass 2: final sequential names Layout1, Layout2, ...
                    for (int idx = 0; idx < paperLayouts.Count; idx++)
                    {
                        string finalName = $"Layout{idx + 1}";
                        try
                        {
                            paperLayouts[idx].Layout.Name = finalName;
                            paperLayouts[idx].Layout.TabOrder = idx + 1;
                            logger?.Invoke($"Finalized layout tab: '{finalName}' (TabOrder={idx + 1}).");
                        }
                        catch (Exception ex)
                        {
                            logger?.Invoke($"Warning in final rename for {finalName}: {ex.Message}");
                        }
                    }
                }
                catch (Exception ex)
                {
                    logger?.Invoke($"Warning in final sequential rename pass: {ex.Message}");
                }

                doc.Save();
                doc.Close(false);
                doc = null;

                return File.Exists(combinedDwgPath) && new FileInfo(combinedDwgPath).Length > 0;
            }
            catch (Exception ex)
            {
                logger?.Invoke($"Error in MergeViaCom: {ex.Message}");
                return false;
            }
            finally
            {
                if (doc != null)
                {
                    try { doc.Close(false); } catch { }
                    try { Marshal.ReleaseComObject(doc); } catch { }
                }
                if (acadApp != null)
                {
                    if (startedNew)
                        try { acadApp.Quit(); } catch { }
                    try { Marshal.ReleaseComObject(acadApp); } catch { }
                }
            }
        }

        private static void WaitForIdle(dynamic doc, int timeoutMs = 15_000)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                try
                {
                    string cmdNames = Convert.ToString(doc.GetVariable("CMDNAMES")) ?? "";
                    if (string.IsNullOrEmpty(cmdNames)) return;
                }
                catch { return; }
                Thread.Sleep(50);
            }
        }

        private static bool MergeViaAcCoreConsole(
            string accorePath,
            string combinedDwgPath,
            IList<string> dwgsToImport,
            HashSet<string> preservedLayoutNames,
            Action<string>? logger)
        {
            string scrPath = Path.Combine(Path.GetTempPath(), $"ProSheets_Merge_{Guid.NewGuid():N}.scr");
            try
            {
                using (var sw = new StreamWriter(scrPath, false, System.Text.Encoding.ASCII))
                {
                    sw.WriteLine("FILEDIA 0");
                    sw.WriteLine("CMDDIA 0");

                    // Import all layouts from each remaining DWG
                    foreach (var dwg in dwgsToImport)
                    {
                        string safePath = dwg.Replace('\\', '/');
                        sw.WriteLine($"-LAYOUT T \"{safePath}\" *");
                    }

                    // Delete default empty layouts if they were not part of the sheets
                    if (!preservedLayoutNames.Contains("Layout1"))
                        sw.WriteLine("-LAYOUT D Layout1");
                    if (!preservedLayoutNames.Contains("Layout2"))
                        sw.WriteLine("-LAYOUT D Layout2");
                    if (!preservedLayoutNames.Contains("Layout1-Layout2"))
                        sw.WriteLine("-LAYOUT D Layout1-Layout2");

                    sw.WriteLine("QSAVE");
                    sw.WriteLine("_QUIT");
                }

                var psi = new ProcessStartInfo
                {
                    FileName = accorePath,
                    Arguments = $"/i \"{combinedDwgPath}\" /s \"{scrPath}\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WorkingDirectory = Path.GetDirectoryName(combinedDwgPath) ?? string.Empty
                };

                using var process = Process.Start(psi);
                if (process == null) return false;

                bool exited = process.WaitForExit(120_000);
                if (!exited)
                {
                    try { process.Kill(); } catch { }
                    logger?.Invoke("AutoCAD console process timed out.");
                    return false;
                }

                return File.Exists(combinedDwgPath) && new FileInfo(combinedDwgPath).Length > 0;
            }
            catch (Exception ex)
            {
                logger?.Invoke($"Error in MergeViaAcCoreConsole: {ex.Message}");
                return false;
            }
            finally
            {
                try { if (File.Exists(scrPath)) File.Delete(scrPath); } catch { }
            }
        }
    }
}
