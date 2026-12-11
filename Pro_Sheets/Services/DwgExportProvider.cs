using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Pro_Sheets.Models;

namespace Pro_Sheets.Services
{
    /// <summary>
    /// Dedicated provider for Revit DWG export operations with integrated post-processing pipeline.
    /// Handles loading DWG export setups from the Revit document, configuring DWG options,
    /// performing native Revit DWG export into isolated temporary workspaces, detecting external
    /// raster image references, conditionally post-processing via AutoCAD to embed images as OLE
    /// objects, validating output DWGs, and safely falling back to native exports when needed.
    /// </summary>
    public class DwgExportProvider
    {
        private readonly Document _doc;

        public DwgExportProvider(Document doc)
        {
            _doc = doc;
        }

        /// <summary>
        /// Loads all saved DWG export setups from the Revit document.
        /// </summary>
        public static List<string> LoadExportSetups(Document doc)
        {
            var setups = new List<string>();

            try
            {
                var names = ExportDWGSettings.ListNames(doc);
                if (names != null && names.Count > 0)
                {
                    setups.AddRange(names);
                }
            }
            catch
            {
                try
                {
                    var collectorSetups = new FilteredElementCollector(doc)
                        .OfClass(typeof(ExportDWGSettings))
                        .Cast<ExportDWGSettings>()
                        .Select(s => s.Name)
                        .Where(n => !string.IsNullOrWhiteSpace(n))
                        .OrderBy(n => n)
                        .ToList();
                    setups.AddRange(collectorSetups);
                }
                catch { }
            }

            if (!setups.Any())
            {
                setups.Add("In-Session Setup");
            }

            return setups;
        }

        /// <summary>
        /// Exports a batch of ExportJob items to DWG with independent per-job post-processing.
        /// When <see cref="ExportFormatOptions.CombineIntoSingleFile"/> is true, all selected sheets
        /// are merged into a single DWG file with separate Paper Space layout tabs for each sheet.
        /// Failure on one sheet will not abort the batch.
        /// </summary>
        public void ExportDwgJobs(
            List<ExportJob> jobs,
            string outputFolder,
            ref int done, int total,
            IProgress<(string format, string sheetNumber, int percent, ExportStatus status)>? progress,
            ExportFormatOptions? formatOptions = null)
        {
            Directory.CreateDirectory(outputFolder);

            bool combine = formatOptions?.CombineIntoSingleFile ?? false;

            // When combining, export each sheet into a temp staging folder first,
            // then merge them all into a single DWG containing all sheet layout tabs.
            string effectiveFolder = outputFolder;
            string? stagingFolder = null;
            if (combine)
            {
                stagingFolder = Path.Combine(Path.GetTempPath(), "ProSheets_DWG_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(stagingFolder);
                effectiveFolder = stagingFolder;
            }

            var names = ResolveUniqueFilenames(jobs);
            var defaultSettings = jobs.FirstOrDefault()?.DwgSettings ?? new DwgExportSettings();

            // Reusable AutoCAD service for the batch if OLE embedding is requested and AutoCAD is available
            AutoCadOleBindingService? sharedOleService = null;
            bool anyOleRequested = jobs.Any(j => (j.DwgSettings ?? defaultSettings).BindImagesAsOle);
            if (anyOleRequested && AutoCadAvailabilityService.IsAvailable())
            {
                try
                {
                    sharedOleService = new AutoCadOleBindingService();
                }
                catch { }
            }

            // Pre-batch pcp purge to clean output directory
            PurgePcpFilesFromOutputFolder(effectiveFolder, defaultSettings.CleanPcpFilesAfterExport);
            PurgeCompanionImagesFromOutputFolder(effectiveFolder);

            try
            {
                foreach (var job in jobs)
                {
                    try
                    {
                        var dwgSettings = job.DwgSettings ?? defaultSettings;
                        // IMPORTANT: Always build a fresh DWGExportOptions instance per job.
                        // Revit's doc.Export() mutates the options object internally, so reusing
                        // a cached instance across multiple sheets corrupts options for sheets 2+.
                        DWGExportOptions dwgOptions = BuildDwgOptions(dwgSettings, formatOptions);

                        string name = names[job];

                        // Periodic recycle check: after ~10 sheets or 40 images, recycle AutoCAD process
                        // to refresh GDI/heap resources and prevent ntdll heap corruption crashes.
                        if (sharedOleService?.ShouldRecycle() == true)
                        {
                            sharedOleService.Recycle(msg => job.AddLog(msg));
                        }

                        // Verify the shared AutoCAD connection is still alive before each sheet.
                        // If AutoCAD crashed mid-batch, Reset() discards the dead handle so the
                        // next ProcessDwg call automatically reconnects, keeping the batch running.
                        if (sharedOleService != null && !sharedOleService.IsAlive)
                        {
                            sharedOleService.Reset(msg => job.AddLog(msg));
                        }

                        job.Status = ExportStatus.Exporting;
                        progress?.Report(("DWG", job.SheetNumber, CalcPercent(done, total), ExportStatus.Exporting));

                        bool success = false;
                        using (ViewExportStateManager.ApplyTemporaryExportSettings(_doc, job.ViewSheetId, formatOptions))
                        {
                            success = ProcessSingleDwgJob(job, name, dwgOptions, dwgSettings, effectiveFolder, sharedOleService);
                        }

                        // Validate DWG actually exists and has size > 0
                        string destDwg = Path.Combine(effectiveFolder, name + ".dwg");
                        bool dwgValid = success && File.Exists(destDwg) && new FileInfo(destDwg).Length > 0;

                        // Clean PCP files immediately after each sheet ONLY IF DWG EXPORT SUCCEEDED
                        if (dwgValid)
                        {
                            if (dwgSettings.CleanPcpFilesAfterExport)
                            {
                                CleanPcpFiles(effectiveFolder, name);
                                job.PcpCleaned = true;
                                job.AddLog("PCP plot configuration file cleaned after successful export.");
                            }
                            else
                            {
                                job.PcpCleaned = false;
                                job.AddLog("PCP plot configuration file preserved.");
                            }
                        }
                        else
                        {
                            job.PcpCleaned = false;
                            job.AddLog("DWG export failed. Temporary files preserved for diagnostics.");
                        }

                        done++;
                        job.Status = dwgValid ? ExportStatus.Done : ExportStatus.Failed;
                        progress?.Report(("DWG", job.SheetNumber, CalcPercent(done, total), job.Status));
                    }
                    catch (Exception ex)
                    {
                        done++;
                        job.Status = ExportStatus.Failed;
                        job.PcpCleaned = false;
                        string err = $"DWG export error on {job.SheetNumber}: {ex.Message}";
                        job.WarningMessage = err;
                        job.AddLog($"EXCEPTION on sheet {job.SheetNumber}: {ex}");
                        progress?.Report(("DWG", job.SheetNumber, CalcPercent(done, total), ExportStatus.Failed));
                    }
                }

                // ── Combine: merge all staged sheet DWGs into a single multi-layout DWG ──
                if (combine && stagingFolder != null)
                {
                    try
                    {
                        string projectName = SanitizeFileName(
                            Path.GetFileNameWithoutExtension(_doc.PathName));
                        if (string.IsNullOrWhiteSpace(projectName))
                            projectName = "Export";

                        string combinedName = projectName + "_Combined";
                        string combinedDwgPath = Path.Combine(outputFolder, combinedName + ".dwg");

                        var stagedDwgPaths = new List<string>();
                        var sheetNames = new List<string>();
                        foreach (var job in jobs)
                        {
                            string name = names[job];
                            string p = Path.Combine(stagingFolder, name + ".dwg");
                            if (File.Exists(p)) stagedDwgPaths.Add(p);
                            if (!string.IsNullOrWhiteSpace(job.SheetNumber)) sheetNames.Add(job.SheetNumber);
                            if (!string.IsNullOrWhiteSpace(job.SheetName)) sheetNames.Add(job.SheetName);
                        }

                        bool merged = DwgLayoutMergeService.MergeDwgsIntoSingleFile(
                            stagedDwgPaths,
                            combinedDwgPath,
                            sheetNames,
                            msg => jobs.FirstOrDefault()?.AddLog(msg));

                        if (merged)
                        {
                            // Copy any companion non-DWG files (companion images, etc.) to outputFolder
                            foreach (var file in Directory.GetFiles(stagingFolder))
                            {
                                string ext = Path.GetExtension(file);
                                if (!ext.Equals(".dwg", StringComparison.OrdinalIgnoreCase))
                                {
                                    string dest = Path.Combine(outputFolder, Path.GetFileName(file));
                                    try { File.Copy(file, dest, true); } catch { }
                                }
                            }

                            // Update all jobs to report the single combined output file
                            foreach (var job in jobs)
                            {
                                job.OutputFileName = Path.GetFileName(combinedDwgPath);
                                job.AddLog($"Sheet layout placed into combined multi-layout DWG: {Path.GetFileName(combinedDwgPath)}");
                            }
                        }
                        else
                        {
                            // Merge failed (e.g. AutoCAD not available) — copy individual DWGs without zipping
                            foreach (var file in Directory.GetFiles(stagingFolder))
                            {
                                string dest = Path.Combine(outputFolder, Path.GetFileName(file));
                                try { File.Copy(file, dest, true); } catch { }
                            }

                            foreach (var job in jobs)
                            {
                                string warn = "AutoCAD is required to merge sheets into a single multi-layout DWG. Individual DWG files exported instead.";
                                job.WarningMessage = warn;
                                job.AddLog($"WARNING: {warn}");
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        // Fallback on exception: deliver individual DWGs to output folder
                        try
                        {
                            foreach (var file in Directory.GetFiles(stagingFolder))
                            {
                                string dest = Path.Combine(outputFolder, Path.GetFileName(file));
                                File.Copy(file, dest, true);
                            }
                        }
                        catch { }
                        _ = ex.Message;
                    }
                    finally
                    {
                        // Clean up the temporary staging folder
                        try { Directory.Delete(stagingFolder, true); } catch { }
                    }
                }
            }
            finally
            {
                sharedOleService?.Dispose();

                // Ensure staging folder is cleaned even on unexpected exceptions
                if (combine && stagingFolder != null && Directory.Exists(stagingFolder))
                {
                    try { Directory.Delete(stagingFolder, true); } catch { }
                }
            }
        }

        /// <summary>
        /// Exports sheets/views to DWG using the chosen export setup and xref configuration.
        /// </summary>
        public void ExportDwg(
            List<SheetItem> items,
            string outputFolder,
            DwgExportSettings dwgSettings,
            ref int done, int total,
            IProgress<(string format, string sheetNumber, int percent, ExportStatus status)>? progress,
            ExportFormatOptions? formatOptions = null)
        {
            Directory.CreateDirectory(outputFolder);

            var defaultSettings = dwgSettings ?? new DwgExportSettings();
            DWGExportOptions dwgOptions = BuildDwgOptions(defaultSettings, formatOptions);

            AutoCadOleBindingService? sharedOleService = null;
            if (defaultSettings.BindImagesAsOle && AutoCadAvailabilityService.IsAvailable())
            {
                try
                {
                    sharedOleService = new AutoCadOleBindingService();
                }
                catch { }
            }

            // Pre-batch pcp purge to clean output directory
            PurgePcpFilesFromOutputFolder(outputFolder, defaultSettings.CleanPcpFilesAfterExport);

            try
            {
                foreach (var item in items)
                {
                    try
                    {
                        string name = SanitizeFileName(
                            string.IsNullOrWhiteSpace(item.CustomFileName)
                                ? $"{item.Number} - {item.Name}"
                                : item.CustomFileName);

                        progress?.Report(("DWG", item.Number, CalcPercent(done, total), ExportStatus.Exporting));

                        if (sharedOleService?.ShouldRecycle() == true)
                        {
                            sharedOleService.Recycle();
                        }

                        // Verify the shared AutoCAD connection is still alive before each sheet.
                        if (sharedOleService != null && !sharedOleService.IsAlive)
                        {
                            sharedOleService.Reset();
                        }

                        var dummyJob = new ExportJob
                        {
                            ViewSheetId = item.Id,
                            SheetNumber = item.Number,
                            SheetName = item.Name,
                            Format = ExportFormat.Dwg,
                            DwgSettings = defaultSettings
                        };

                        bool success = false;
                        using (ViewExportStateManager.ApplyTemporaryExportSettings(_doc, item.Id, formatOptions))
                        {
                            success = ProcessSingleDwgJob(dummyJob, name, dwgOptions, defaultSettings, outputFolder, sharedOleService);
                        }

                        // Clean pcp files immediately after each sheet
                        PurgePcpFilesFromOutputFolder(outputFolder, defaultSettings.CleanPcpFilesAfterExport);

                        done++;
                        progress?.Report(("DWG", item.Number, CalcPercent(done, total),
                            success ? ExportStatus.Done : ExportStatus.Failed));
                    }
                    catch
                    {
                        done++;
                        progress?.Report(("DWG", item.Number, CalcPercent(done, total), ExportStatus.Failed));
                    }
                }
            }
            finally
            {
                sharedOleService?.Dispose();

                // Post-batch pcp purge
                PurgePcpFilesFromOutputFolder(outputFolder, defaultSettings.CleanPcpFilesAfterExport);
            }
        }

        /// <summary>
        /// Backwards-compatible overload taking ExportFormatOptions.
        /// </summary>
        public void ExportDwg(
            List<SheetItem> items,
            string outputFolder,
            ExportFormatOptions options,
            ref int done, int total,
            IProgress<(string format, string sheetNumber, int percent, ExportStatus status)>? progress)
        {
            ExportDwg(items, outputFolder, options.ToDwgExportSettings(), ref done, total, progress, options);
        }

        /// <summary>
        /// Executes the complete 7-stage DWG export and post-processing pipeline for a single job:
        /// 1. Native Revit DWG export into isolated Temp/JobId/Export/ workspace.
        /// 2. Inspection & detection of actual external raster image references.
        /// 3. If no images exist, copies clean native DWG to output folder.
        /// 4. If images exist and AutoCAD is unavailable, copies native DWG + loose images and logs clear warning.
        /// 5. If images exist and AutoCAD is available, copies to Temp/JobId/Processing/ and embeds images as OLE.
        /// 6. Validates the processed DWG in Temp/JobId/Final/.
        /// 7. Copies validated DWG to output folder and cleans up temporary staging workspace.
        /// </summary>
        private bool ProcessSingleDwgJob(
            ExportJob job,
            string name,
            DWGExportOptions dwgOptions,
            DwgExportSettings dwgSettings,
            string outputFolder,
            AutoCadOleBindingService? sharedOleService)
        {
            using var workspace = new TempExportWorkspace();
            try
            {
                job.OutputFileName = name + ".dwg";

                // Ensure existing destination DWG is not marked read-only or locked
                string destExistingDwg = Path.Combine(outputFolder, name + ".dwg");
                if (File.Exists(destExistingDwg))
                {
                    try { File.SetAttributes(destExistingDwg, FileAttributes.Normal); } catch { }
                }

                // ── Stage 1 & 2: Native Revit DWG Export into Staging Directory ──
                _doc.Export(workspace.ExportDir, name, new List<ElementId> { job.ViewSheetId }, dwgOptions);
                job.AddLog("Native DWG export completed.");

                string stagedDwgPath = Path.Combine(workspace.ExportDir, name + ".dwg");
                if (!File.Exists(stagedDwgPath) || new FileInfo(stagedDwgPath).Length == 0)
                {
                    job.AddLog($"Export failed: output DWG was not found at '{stagedDwgPath}'.");
                    return false;
                }

                // ── Stage 3: Detect external raster image references ──
                var detection = DwgImageReferenceDetector.Detect(stagedDwgPath, workspace.ExportDir);

                // External references handling (Option 1)
                bool xrefsOk = DeliverAndValidateXrefsIfConfigured(workspace.ExportDir, outputFolder, name, dwgSettings, job);
                if (!xrefsOk)
                {
                    job.AddLog("External reference validation failed.");
                    return false;
                }

                // Option 2: Bind Images as OLE in DWG File
                if (!dwgSettings.BindImagesAsOle)
                {
                    // OFF: Leave normal Revit raster-image references in the DWG and deliver loose images
                    DeliverNativeExport(workspace.ExportDir, outputFolder, name, dwgSettings);
                    int loose = CopyCompanionImagesToOutputFolder(workspace.ExportDir, outputFolder, name);
                    job.ImagesEmbeddedCount = 0;
                    job.ExternalImagesCount = loose;
                    job.AddLog($"OLE binding disabled: {loose} external raster image reference(s) preserved in output folder.");
                    return true;
                }

                // OLE is ON:
                if (!detection.HasRasterReferences)
                {
                    // No raster images on this sheet
                    job.ImagesEmbeddedCount = 0;
                    job.ExternalImagesCount = 0;
                    job.AddLog("No external raster image references detected.");
                    DeliverNativeExport(workspace.ExportDir, outputFolder, name, dwgSettings);
                    return true;
                }

                // External raster references exist
                job.AddLog($"External raster image references detected: {detection.Images.Count}.");

                // Check AutoCAD 2026+ availability
                bool isAutoCadAvailable = AutoCadAvailabilityService.IsAvailable(out string acadVersion, out _);
                if (!isAutoCadAvailable)
                {
                    string warn = "AutoCAD 2026+ unavailable — images could not be embedded";
                    job.WarningMessage = warn;
                    job.AddLog($"WARNING: {warn}. Preserving DWG with external raster references.");
                    DeliverNativeExport(workspace.ExportDir, outputFolder, name, dwgSettings);
                    int loose = CopyCompanionImagesToOutputFolder(workspace.ExportDir, outputFolder, name);
                    job.ImagesEmbeddedCount = 0;
                    job.ExternalImagesCount = loose;
                    return true;
                }

                // AutoCAD is available: Embed images as OLE
                string processingDwgPath = Path.Combine(workspace.ProcessingDir, name + ".dwg");
                File.Copy(stagedDwgPath, processingDwgPath, true);

                foreach (var img in detection.Images)
                {
                    string destImg = Path.Combine(workspace.ProcessingDir, Path.GetFileName(img.ImagePath));
                    File.Copy(img.ImagePath, destImg, true);
                    img.ImagePath = destImg;
                }

                bool localServiceCreated = false;
                var oleService = sharedOleService;
                if (oleService == null)
                {
                    oleService = new AutoCadOleBindingService();
                    localServiceCreated = true;
                }

                AutoCadBindingResult bindingResult;
                try
                {
                    bindingResult = oleService.ProcessDwg(
                        processingDwgPath,
                        detection.Images,
                        msg => job.AddLog(msg));
                }
                finally
                {
                    if (localServiceCreated)
                    {
                        oleService.Dispose();
                    }
                }

                if (!bindingResult.Success && bindingResult.ImagesEmbeddedCount == 0)
                {
                    string failMsg = $"OLE embedding failed: {bindingResult.ErrorMessage}";
                    job.WarningMessage = failMsg;
                    job.AddLog($"WARNING: {failMsg}. Exporting DWG with external image references.");
                    DeliverNativeExport(workspace.ExportDir, outputFolder, name, dwgSettings);
                    int loose = CopyCompanionImagesToOutputFolder(workspace.ExportDir, outputFolder, name);
                    job.ImagesEmbeddedCount = 0;
                    job.ExternalImagesCount = loose;
                    return true;
                }

                // Stage 6: Validate final DWG
                string finalStagedDwg = Path.Combine(workspace.FinalDir, name + ".dwg");
                File.Copy(processingDwgPath, finalStagedDwg, true);

                var embeddedImagePaths = new System.Collections.Generic.List<string>();
                foreach (var img in detection.Images) embeddedImagePaths.Add(img.ImagePath);
                var validation = DwgValidationService.Validate(stagedDwgPath, finalStagedDwg, embeddedImagePaths);
                if (!validation.IsValid)
                {
                    string warn = $"DWG validation warning: {validation.ErrorMessage}";
                    job.WarningMessage = warn;
                    job.AddLog($"WARNING: {warn}. The original DWG was preserved.");
                    DeliverNativeExport(workspace.ExportDir, outputFolder, name, dwgSettings);
                    int loose = CopyCompanionImagesToOutputFolder(workspace.ExportDir, outputFolder, name);
                    job.ImagesEmbeddedCount = 0;
                    job.ExternalImagesCount = loose;
                    return true;
                }

                job.AddLog("DWG validation completed successfully.");

                // Stage 7: Deliver validated DWG (images embedded, no loose files needed)
                string destFinalDwg = Path.Combine(outputFolder, name + ".dwg");
                File.Copy(finalStagedDwg, destFinalDwg, true);

                // Purge companion images from output folder for successfully embedded items
                PurgeCompanionImagesFromOutputFolder(outputFolder, name);

                // If any images could not be embedded, copy them as loose companion files so drawing is never incomplete
                if (bindingResult.FailedImagePaths != null && bindingResult.FailedImagePaths.Count > 0)
                {
                    foreach (var failedImg in bindingResult.FailedImagePaths)
                    {
                        try
                        {
                            string dest = Path.Combine(outputFolder, Path.GetFileName(failedImg));
                            File.Copy(failedImg, dest, true);
                        }
                        catch { }
                    }
                    job.ExternalImagesCount = bindingResult.FailedImagePaths.Count;
                }
                else
                {
                    job.ExternalImagesCount = 0;
                }

                job.ImagesEmbeddedCount = bindingResult.ImagesEmbeddedCount;
                job.AddLog($"Final DWG saved successfully ({bindingResult.ImagesEmbeddedCount} image(s) embedded as OLE).");
                return true;
            }
            catch (Exception ex)
            {
                job.AddLog($"Unexpected error processing DWG: {ex.Message}.");
                try
                {
                    DeliverNativeExport(workspace.ExportDir, outputFolder, name, dwgSettings);
                    int loose = CopyCompanionImagesToOutputFolder(workspace.ExportDir, outputFolder, name);
                    job.ImagesEmbeddedCount = 0;
                    job.ExternalImagesCount = loose;
                    job.WarningMessage = $"Recovered with native export: {ex.Message}";
                    return true;
                }
                catch
                {
                    return false;
                }
            }
        }

        private static void DeliverNativeExport(
            string exportDir,
            string outputFolder,
            string baseFileName,
            DwgExportSettings dwgSettings)
        {
            string srcDwg = Path.Combine(exportDir, baseFileName + ".dwg");
            if (File.Exists(srcDwg))
            {
                string destDwg = Path.Combine(outputFolder, baseFileName + ".dwg");
                File.Copy(srcDwg, destDwg, true);
            }

            // Copy unmerged view DWGs if configured
            DeliverAndValidateXrefsIfConfigured(exportDir, outputFolder, baseFileName, dwgSettings);
        }

        private static bool DeliverAndValidateXrefsIfConfigured(
            string exportDir,
            string outputFolder,
            string baseFileName,
            DwgExportSettings dwgSettings,
            ExportJob? job = null)
        {
            if (!dwgSettings.ExportViewsAndLinksAsExternalReferences) return true;

            var files = Directory.GetFiles(exportDir, "*.dwg");
            int xrefCount = 0;

            foreach (var file in files)
            {
                string fileName = Path.GetFileName(file);
                if (!fileName.Equals(baseFileName + ".dwg", StringComparison.OrdinalIgnoreCase))
                {
                    string destXref = Path.Combine(outputFolder, fileName);
                    try
                    {
                        File.Copy(file, destXref, true);
                        if (!File.Exists(destXref) || new FileInfo(destXref).Length == 0)
                        {
                            job?.AddLog($"External reference file failed validation: '{fileName}'.");
                            return false;
                        }
                        xrefCount++;
                    }
                    catch (Exception ex)
                    {
                        job?.AddLog($"Failed copying external reference '{fileName}': {ex.Message}");
                        return false;
                    }
                }
            }

            if (xrefCount > 0)
            {
                job?.AddLog($"External references verified: {xrefCount} reference file(s) created and validated.");
            }
            return true;
        }

        private static int CopyCompanionImagesToOutputFolder(string exportDir, string outputFolder, string baseFileName)
        {
            int copied = 0;
            var imageExtensions = new[] { ".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff" };
            foreach (var ext in imageExtensions)
            {
                var files = Directory.GetFiles(exportDir, $"*{ext}");
                foreach (var file in files)
                {
                    try
                    {
                        string dest = Path.Combine(outputFolder, Path.GetFileName(file));
                        File.Copy(file, dest, true);
                        copied++;
                    }
                    catch { }
                }
            }
            return copied;
        }

        /// <summary>
        /// Cleans auxiliary PCP plot configuration files from the output folder.
        /// Preserves DWG files and any companion images needed for drawing display.
        /// </summary>
        private static void PurgePcpFilesFromOutputFolder(string outputFolder, bool cleanPcp = true)
        {
            if (!cleanPcp || !Directory.Exists(outputFolder)) return;

            try
            {
                foreach (var file in Directory.GetFiles(outputFolder, "*.pcp"))
                {
                    try
                    {
                        File.SetAttributes(file, FileAttributes.Normal);
                        File.Delete(file);
                    }
                    catch { }
                }
            }
            catch { }
        }

        /// <summary>
        /// Purges any loose companion raster images (JPG, PNG, etc.) from the output folder.
        /// When DWG images are embedded as internal OLE objects, external image files are not needed.
        /// </summary>
        private static void PurgeCompanionImagesFromOutputFolder(string outputFolder, string? baseFileName = null)
        {
            try
            {
                if (!Directory.Exists(outputFolder)) return;

                var imageExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    ".jpg", ".jpeg", ".png", ".bmp", ".tif", ".tiff", ".gif", ".webp"
                };

                foreach (var file in Directory.GetFiles(outputFolder))
                {
                    string ext = Path.GetExtension(file);
                    if (imageExtensions.Contains(ext))
                    {
                        if (string.IsNullOrEmpty(baseFileName))
                        {
                            try
                            {
                                File.SetAttributes(file, FileAttributes.Normal);
                                File.Delete(file);
                            }
                            catch { }
                        }
                        else
                        {
                            string fn = Path.GetFileNameWithoutExtension(file);
                            if (baseFileName != null && (fn.StartsWith(baseFileName, StringComparison.OrdinalIgnoreCase) ||
                                baseFileName.StartsWith(fn, StringComparison.OrdinalIgnoreCase)) ||
                                fn.IndexOf("Client", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                fn.IndexOf("Logo", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                try
                                {
                                    File.SetAttributes(file, FileAttributes.Normal);
                                    File.Delete(file);
                                }
                                catch { }
                            }
                        }
                    }
                }
            }
            catch { }
        }

        public DWGExportOptions BuildDwgOptions(DwgExportSettings dwgSettings, ExportFormatOptions? formatOptions = null)
        {
            DWGExportOptions? dwgOptions = null;

            if (!string.IsNullOrWhiteSpace(dwgSettings.ExportSetupName) &&
                !dwgSettings.ExportSetupName.Equals("In-Session Setup", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var setupElement = ExportDWGSettings.FindByName(_doc, dwgSettings.ExportSetupName);
                    if (setupElement != null)
                    {
                        dwgOptions = setupElement.GetDWGExportOptions();
                    }
                }
                catch { }
            }

            dwgOptions ??= new DWGExportOptions
            {
                FileVersion = ACADVersion.Default,
                ExportingAreas = false
            };

            // External references configuration:
            // If ExportViewsAndLinksAsExternalReferences is TRUE:
            //   Views on sheets and links are exported as external references (MergedViews = false).
            // If ExportViewsAndLinksAsExternalReferences is FALSE:
            //   Views are merged into a single DWG (MergedViews = true).
            dwgOptions.MergedViews = !dwgSettings.ExportViewsAndLinksAsExternalReferences;

            // 1. Export solids as ACIS boundary representation solids so that curved pipe surfaces,
            // cylinders, and equipment are true solid geometry in AutoCAD without faceted broken edges.
            dwgOptions.ExportOfSolids = SolidGeometry.ACIS;

            // 2. TrueColorPerView: Each view (3D, section, floor plan) keeps its exact on-screen RGB colors.
            // Respects per-view graphic overrides, shading, and pipe system colors.
            dwgOptions.Colors = ExportColorMode.TrueColorPerView;

            // 3. Preserve coincident lines vs Region edges mask coincident lines (Option 7)
            if (formatOptions != null)
            {
                dwgOptions.PreserveCoincidentLines = !formatOptions.RegionEdgesMaskCoincidentLines;
            }
            else
            {
                dwgOptions.PreserveCoincidentLines = true;
            }

            // 4. Exact TrueType font placement & line formatting
            dwgOptions.TextTreatment = TextTreatment.Exact;

            // 5. Keep all element graphic overrides, halftones, lineweights as displayed on sheet
            dwgOptions.PropOverrides = PropOverrideMode.ByEntity;

            // 6. Scale line patterns to paper space for crisp linework at 1:1 sheet scale
            dwgOptions.LineScaling = LineScaling.PaperSpace;

            // 7. Clean drawing / auxiliary non-plot elements (Options 2, 3, 4)
            if (formatOptions != null)
            {
                dwgOptions.HideReferencePlane = formatOptions.HideRefWorkPlanes;
                dwgOptions.HideScopeBox = formatOptions.HideScopeBoxes;
                dwgOptions.HideUnreferenceViewTags = formatOptions.HideUnreferencedViewTags;
            }
            else
            {
                dwgOptions.HideReferencePlane = true;
                dwgOptions.HideScopeBox = true;
                dwgOptions.HideUnreferenceViewTags = true;
            }

            return dwgOptions;
        }

        private static void CleanPcpFiles(string outputFolder, string baseFileName)
        {
            try
            {
                string pcpFile = Path.Combine(outputFolder, baseFileName + ".pcp");
                if (File.Exists(pcpFile))
                {
                    try { File.Delete(pcpFile); } catch { }
                }

                var pcpFiles = Directory.GetFiles(outputFolder, baseFileName + "*.pcp");
                foreach (var file in pcpFiles)
                {
                    try { File.Delete(file); } catch { }
                }
            }
            catch { }
        }

        private static int CalcPercent(int done, int total)
            => total == 0 ? 100 : (int)Math.Round(done * 100.0 / total);

        private static string SanitizeFileName(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            return name.Trim();
        }

        /// <summary>
        /// Builds a filename for each job and detects collisions.
        /// When two or more jobs would produce the same filename (e.g. because the
        /// custom template contains only project-level tokens), the sheet number is
        /// appended to each colliding name so every job gets a unique output file.
        /// </summary>
        internal static Dictionary<ExportJob, string> ResolveUniqueFilenames(IList<ExportJob> jobs)
        {
            var raw = new Dictionary<ExportJob, string>(jobs.Count);
            foreach (var job in jobs)
            {
                string name = SanitizeFileName(
                    string.IsNullOrWhiteSpace(job.CustomFilename)
                        ? $"{job.SheetNumber} - {job.SheetName}".Trim(' ', '-')
                        : job.CustomFilename);

                if (string.IsNullOrWhiteSpace(name))
                    name = "Sheet_" + job.ViewSheetId;

                // Cap base sheet name length to 85 characters to guarantee that when Revit exports
                // external reference DWGs with long view names appended, MAX_PATH (260) is never exceeded.
                if (name.Length > 85)
                {
                    name = name.Substring(0, 85).TrimEnd(' ', '-', '_');
                }

                raw[job] = name;
            }

            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var n in raw.Values)
            {
                counts.TryGetValue(n, out int c);
                counts[n] = c + 1;
            }

            var resolved = new Dictionary<ExportJob, string>(jobs.Count);
            foreach (var job in jobs)
            {
                string name = raw[job];
                if (counts[name] > 1 && !string.IsNullOrWhiteSpace(job.SheetNumber))
                {
                    string suffix = SanitizeFileName(job.SheetNumber);
                    if (name.IndexOf(suffix, StringComparison.OrdinalIgnoreCase) < 0)
                        name = $"{name} - {suffix}";
                }
                resolved[job] = name;
            }

            return resolved;
        }
    }
}
