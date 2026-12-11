using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace Pro_Sheets.Services
{
#pragma warning disable CS8600, CS8602
    /// <summary>
    /// Result of an AutoCAD OLE image binding operation.
    /// </summary>
    public class AutoCadBindingResult
    {
        public bool Success { get; set; }
        public string ErrorMessage { get; set; } = string.Empty;
        public int ImagesEmbeddedCount { get; set; }
        public List<string> FailedImagePaths { get; } = new List<string>();

        public static AutoCadBindingResult Ok(int count)    => new AutoCadBindingResult { Success = true,  ImagesEmbeddedCount = count };
        public static AutoCadBindingResult Fail(string msg) => new AutoCadBindingResult { Success = false, ErrorMessage = msg };
    }

    /// <summary>
    /// Post-processes an exported Revit DWG to replace every external AcDbRasterImage
    /// reference with a fully self-contained embedded image (AcDbOle2Frame).
    /// Uses AutoCAD COM Automation with Windows Clipboard PASTECLIP.
    /// The resulting DWG has NO external JPG/PNG image dependencies.
    /// </summary>
    public class AutoCadOleBindingService : IDisposable
    {
        private dynamic? _acadApp;
        private Process? _acadProcess;
        private bool     _startedNewInstance;
        private bool     _isDisposed;
        private int      _sheetsProcessedCount;
        private int      _imagesEmbeddedTotalCount;
        /// <summary>True immediately after Recycle() until AutoCAD is confirmed fully connected.</summary>
        private bool     _justRecycled;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        /// <summary>
        /// Matched pair of a DwgImageInfo and its AutoCAD entity references.
        /// </summary>
        private class RasterEntityMatch
        {
            public DwgImageInfo Info         { get; set; } = null!;
            public dynamic      Entity       { get; set; } = null!;
            public dynamic      Layout       { get; set; } = null!;
            public bool         IsModelSpace { get; set; }
            /// <summary>Lower-left insertion point in Layout coordinates (WCS).</summary>
            public double[]     InsertionPt  { get; set; } = new double[3];
            public double       Width        { get; set; }
            public double       Height       { get; set; }
            public double       Rotation     { get; set; }
            public string       Layer        { get; set; } = string.Empty;
            public string       EntityName   { get; set; } = string.Empty;
            public dynamic?     BlockDef     { get; set; }
        }

        public AutoCadOleBindingService() { }

        /// <summary>True while the internally-held AutoCAD COM handle appears reachable and process is alive.</summary>
        public bool IsAlive
        {
            get
            {
                if (object.ReferenceEquals(_acadApp, null)) return false;
                try
                {
                    if (_acadProcess != null && _acadProcess.HasExited) return false;
                    var _ = _acadApp.Documents.Count;
                    return true;
                }
                catch { return false; }
            }
        }

        /// <summary>
        /// Returns true if AutoCAD has processed enough sheets or embedded enough images that
        /// a process recycle is recommended to prevent AutoCAD heap corruption and GDI leaks.
        /// </summary>
        public bool ShouldRecycle()
        {
            return _sheetsProcessedCount >= 10 || _imagesEmbeddedTotalCount >= 40;
        }

        /// <summary>
        /// Gracefully closes and releases the AutoCAD process, allowing the next sheet to spin up
        /// a fresh instance with a clean heap and zero accumulated GDI/memory leaks.
        /// </summary>
        public void Recycle(Action<string>? logger = null)
        {
            logger?.Invoke($"Recycling AutoCAD engine to refresh system heap (processed {_sheetsProcessedCount} sheets, {_imagesEmbeddedTotalCount} images embedded).");
            _sheetsProcessedCount = 0;
            _imagesEmbeddedTotalCount = 0;

            if (!object.ReferenceEquals(_acadApp, null))
            {
                object? app = _acadApp;
                _acadApp = null;

                try
                {
                    dynamic dApp = app!;
                    try
                    {
                        int count = dApp.Documents.Count;
                        for (int i = count - 1; i >= 0; i--)
                        {
                            try { dApp.Documents.Item(i).Close(false); } catch { }
                        }
                    }
                    catch { }

                    try { dApp.Quit(); } catch { }
                }
                catch { }

                try
                {
                    if (Marshal.IsComObject(app!))
                    {
                        Marshal.FinalReleaseComObject(app!);
                    }
                }
                catch { }
            }

            try
            {
                if (_acadProcess != null)
                {
                    if (!_acadProcess.HasExited)
                    {
                        if (!_acadProcess.WaitForExit(3000))
                        {
                            try { _acadProcess.Kill(); } catch { }
                        }
                    }
                    _acadProcess.Dispose();
                }
            }
            catch { }

            _acadProcess = null;
            _startedNewInstance = false;
            _justRecycled = true;
            GC.Collect();
            PumpingWait(500);
        }

        /// <summary>
        /// Releases a dead COM handle and underlying process so the next ProcessDwg call will reconnect automatically.
        /// </summary>
        public void Reset(Action<string>? logger = null)
        {
            logger?.Invoke("AutoCAD OLE service: resetting COM handle and process state.");
            object? app = _acadApp;
            _acadApp = null;

            if (!object.ReferenceEquals(app, null))
            {
                try
                {
                    if (Marshal.IsComObject(app!))
                    {
                        Marshal.FinalReleaseComObject(app!);
                    }
                }
                catch { }
            }

            try
            {
                if (_acadProcess != null)
                {
                    if (!_acadProcess.HasExited && _startedNewInstance)
                    {
                        try { _acadProcess.Kill(); } catch { }
                    }
                    _acadProcess.Dispose();
                }
            }
            catch { }

            _acadProcess = null;
            _startedNewInstance = false;
            _sheetsProcessedCount = 0;
            _imagesEmbeddedTotalCount = 0;
        }

        // ─────────────────────────────────────────────────────────────────────────────
        //  Public API
        // ─────────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Opens <paramref name="dwgFilePath"/> in AutoCAD, embeds every image matched by
        /// <paramref name="images"/> as an internal AcDbOle2Frame, removes external references,
        /// and saves the DWG as a single self-contained file.
        /// </summary>
        public AutoCadBindingResult ProcessDwg(
            string dwgFilePath,
            IReadOnlyList<DwgImageInfo> images,
            Action<string>? logger = null)
        {
            if (!File.Exists(dwgFilePath))
                return AutoCadBindingResult.Fail($"DWG file not found: '{dwgFilePath}'.");

            if (images == null || images.Count == 0)
                return AutoCadBindingResult.Ok(0);

            logger?.Invoke("AutoCAD OLE binding: starting DWG image post-processing.");

            dynamic? doc = null;
            int embeddedCount = 0;
            IDisposable? messageFilter = null;

            try
            {
                // Register COM message filter so busy/loading states are automatically retried.
                messageFilter = ComMessageFilter.TryRegister();

                // ── Connect / launch AutoCAD ──
                EnsureAutoCadConnected(logger);
                if (object.ReferenceEquals(_acadApp, null))
                    return AutoCadBindingResult.Fail("Could not connect to or launch AutoCAD via COM.");

                // ── Open DWG ──
                logger?.Invoke($"Opening DWG: {Path.GetFileName(dwgFilePath)}");
                var openSw = Stopwatch.StartNew();
                while (openSw.ElapsedMilliseconds < 25_000 && object.ReferenceEquals(doc, null))
                {
                    if (_acadProcess != null && _acadProcess.HasExited)
                    {
                        logger?.Invoke("AutoCAD process terminated unexpectedly during file open.");
                        Reset(logger);
                        return AutoCadBindingResult.Fail("AutoCAD process crashed or exited unexpectedly.");
                    }

                    try
                    {
                        doc = _acadApp!.Documents.Open(dwgFilePath, false);
                    }
                    catch (COMException comEx)
                    {
                        if (_acadProcess != null && _acadProcess.HasExited)
                        {
                            Reset(logger);
                            return AutoCadBindingResult.Fail("AutoCAD process crashed or exited unexpectedly.");
                        }
                        // 0x800706BA = RPC_SERVER_UNAVAILABLE — AutoCAD DCOM not yet fully registered
                        // after a fresh launch or recycle. Use a longer backoff.
                        if ((uint)comEx.ErrorCode == 0x800706BA)
                        {
                            logger?.Invoke($"AutoCAD COM server not yet ready (RPC 0x800706BA), waiting 1500 ms…");
                            PumpingWait(1500);
                        }
                        else
                        {
                            PumpingWait(300);
                        }
                    }
                }

                if (object.ReferenceEquals(doc, null))
                    return AutoCadBindingResult.Fail($"Failed to open DWG in AutoCAD: '{dwgFilePath}'.");

                dynamic liveDoc = doc;
                WaitForIdle(liveDoc);

                // Non-interactive mode — suppress file/dialog prompts
                try { liveDoc.SetVariable("FILEDIA", 0); } catch { }
                try { liveDoc.SetVariable("CMDDIA",  0); } catch { }
                try { liveDoc.SetVariable("ATTREQ",  0); } catch { }
                try { liveDoc.SetVariable("NOMUTT",  1); } catch { }

                // ── Match raster entities (searches paper space layouts AND block definitions) ──
                var matches = MatchRasterEntitiesToImages(liveDoc, images, logger);

                if (matches.Count == 0)
                {
                    logger?.Invoke("No AcDbRasterImage entities matched in DWG — nothing to embed.");
                    liveDoc.Close(false);
                    ReleaseComObject(ref doc);
                    return AutoCadBindingResult.Ok(0);
                }

                logger?.Invoke($"Matched {matches.Count} raster image(s) for OLE embedding.");

                var failedImages = new List<string>();

                // ── Embed each image ──
                foreach (var match in matches)
                {
                    string label = Path.GetFileName(match.Info.ImagePath);
                    logger?.Invoke($"Embedding: {label} [{match.Width:F2} × {match.Height:F2} at ({match.InsertionPt[0]:F2},{match.InsertionPt[1]:F2})]");

                    if (!File.Exists(match.Info.ImagePath))
                    {
                        logger?.Invoke($"  WARNING: image file not found on disk: '{match.Info.ImagePath}'. Skipping.");
                        failedImages.Add(match.Info.ImagePath);
                        continue;
                    }

                    Bitmap? bmp = null;
                    try
                    {
                        bmp = PrepareOpaqueBitmapForOle(match.Info.ImagePath, logger);
                    }
                    catch (Exception ex)
                    {
                        logger?.Invoke($"  WARNING: cannot load bitmap for '{label}': {ex.Message}. Skipping.");
                        failedImages.Add(match.Info.ImagePath);
                        continue;
                    }

                    if (bmp == null)
                    {
                        logger?.Invoke($"  WARNING: cannot prepare bitmap for '{label}'. Skipping.");
                        failedImages.Add(match.Info.ImagePath);
                        continue;
                    }

                    bool ok = false;
                    try
                    {
                        ok = EmbedImageAsOle(liveDoc, match, bmp, logger);
                    }
                    finally
                    {
                        bmp.Dispose();
                    }

                    if (!ok)
                    {
                        logger?.Invoke($"  WARNING: OLE paste did not produce an embedded entity for '{label}'.");
                        failedImages.Add(match.Info.ImagePath);
                        continue;
                    }

                    embeddedCount++;
                    logger?.Invoke($"  OK: '{label}' embedded successfully.");

                    // Inter-image cooldown — allows AutoCAD to finish any deferred redraws
                    // before the next PASTECLIP. Too-short gaps cause clipboard contention
                    // that silently swallows paste commands in long batches.
                    PumpingWait(200);
                }

                // ── Save and close ──
                try { liveDoc.SetVariable("FILEDIA", 1); } catch { }
                try { liveDoc.SetVariable("CMDDIA",  1); } catch { }

                liveDoc.Save();
                WaitForIdle(liveDoc);
                liveDoc.Close(false);
                ReleaseComObject(ref doc);

                PumpingWait(50);

                var result = AutoCadBindingResult.Ok(embeddedCount);
                foreach (var f in failedImages) result.FailedImagePaths.Add(f);

                _sheetsProcessedCount++;
                _imagesEmbeddedTotalCount += embeddedCount;

                if (embeddedCount > 0)
                {
                    logger?.Invoke($"All {embeddedCount} image(s) embedded into DWG. File saved.");
                }
                else if (failedImages.Count > 0)
                {
                    result.Success = false;
                    result.ErrorMessage = $"Failed to embed {failedImages.Count} image(s).";
                }

                return result;
            }
            catch (Exception ex)
            {
                if (!object.ReferenceEquals(doc, null))
                {
                    try { doc!.Close(false); } catch { }
                    ReleaseComObject(ref doc);
                }
                if (_acadProcess != null && _acadProcess.HasExited)
                {
                    Reset(logger);
                }
                return AutoCadBindingResult.Fail($"AutoCAD processing error: {ex.Message}");
            }
            finally
            {
                messageFilter?.Dispose();
            }
        }

        // ─────────────────────────────────────────────────────────────────────────────
        //  Step 1 — Match COM entities to DwgImageInfo (Layouts + Block Definitions)
        // ─────────────────────────────────────────────────────────────────────────────

        private static List<RasterEntityMatch> MatchRasterEntitiesToImages(
            dynamic doc,
            IReadOnlyList<DwgImageInfo> images,
            Action<string>? logger)
        {
            var matches = new List<RasterEntityMatch>();

            // Build fast-lookup dictionaries
            var byName = new Dictionary<string, DwgImageInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var img in images)
            {
                AddIfAbsent(byName, Path.GetFileNameWithoutExtension(img.ImagePath), img);
                AddIfAbsent(byName, Path.GetFileName(img.ImagePath),                 img);
                if (!string.IsNullOrWhiteSpace(img.ImageName))
                    AddIfAbsent(byName, img.ImageName, img);
            }

            var blockRefMap = new Dictionary<string, List<(dynamic blockRef, dynamic layout, bool isModel)>>(StringComparer.OrdinalIgnoreCase);

            try
            {
                dynamic layouts   = doc.Layouts;
                int     layoutCnt = layouts.Count;

                // ── Phase 1: Fast scan of Paper Space Layouts ──
                for (int li = 0; li < layoutCnt; li++)
                {
                    dynamic layout    = layouts.Item(li);
                    string  lName     = (string)layout.Name;
                    bool    isModel   = lName.Equals("Model", StringComparison.OrdinalIgnoreCase);
                    if (isModel) continue;

                    dynamic block  = layout.Block;
                    int     entCnt = block.Count;

                    for (int ei = 0; ei < entCnt; ei++)
                    {
                        try
                        {
                            dynamic ent     = block.Item(ei);
                            string  objName = (string)ent.ObjectName;

                            if (objName.Equals("AcDbRasterImage", StringComparison.OrdinalIgnoreCase))
                            {
                                string entityImageFile = (string)ent.ImageFile;
                                string entityName      = (string)ent.Name;
                                DwgImageInfo? matched  = ResolveImageInfo(byName, images, entityImageFile, entityName);

                                if (matched != null)
                                {
                                    if (TryGetRasterProperties(ent, out double[] insPt, out double comWidth, out double comHeight, out double comRot))
                                    {
                                        string comLayer = (string)ent.Layer;

                                        matched.PositionX = insPt[0];
                                        matched.PositionY = insPt[1];
                                        matched.Width     = comWidth;
                                        matched.Height    = comHeight;
                                        matched.Rotation  = comRot;

                                        matches.Add(new RasterEntityMatch
                                        {
                                            Info         = matched,
                                            Entity       = ent,
                                            Layout       = layout,
                                            IsModelSpace = false,
                                            InsertionPt  = insPt,
                                            Width        = comWidth,
                                            Height       = comHeight,
                                            Rotation     = comRot,
                                            Layer        = comLayer,
                                            EntityName   = entityName,
                                            BlockDef     = null
                                        });
                                    }
                                }
                            }
                            else if (objName.Equals("AcDbBlockReference", StringComparison.OrdinalIgnoreCase))
                            {
                                string bName = (string)ent.Name;
                                if (!blockRefMap.TryGetValue(bName, out var list))
                                {
                                    list = new List<(dynamic, dynamic, bool)>();
                                    blockRefMap[bName] = list;
                                }
                                list.Add((ent, layout, false));
                            }
                        }
                        catch { }
                    }
                }

                // ── Phase 2: Check block definitions referenced on Paper Space (e.g. TitleBlock logos) ──
                foreach (var kvp in blockRefMap)
                {
                    string blkName = kvp.Key;
                    dynamic? blkDef = null;
                    try { blkDef = doc.Blocks.Item(blkName); } catch { }
                    if (blkDef == null) continue;

                    int subCnt = blkDef.Count;
                    for (int si = 0; si < subCnt; si++)
                    {
                        try
                        {
                            dynamic subEnt = blkDef.Item(si);
                            if (!((string)subEnt.ObjectName).Equals("AcDbRasterImage", StringComparison.OrdinalIgnoreCase))
                                continue;

                            string entityImageFile = (string)subEnt.ImageFile;
                            string entityName      = (string)subEnt.Name;
                            DwgImageInfo? matched  = ResolveImageInfo(byName, images, entityImageFile, entityName);

                            if (matched == null)
                            {
                                logger?.Invoke($"  Could not match block raster image '{entityName}' to any supplied image.");
                                continue;
                            }

                            if (!TryGetRasterProperties(subEnt, out double[] subOrigin, out double subWidth, out double subHeight, out double subRot))
                            {
                                logger?.Invoke($"  Could not determine geometric dimensions for '{entityName}'.");
                                continue;
                            }

                            foreach (var (blockRef, targetLayout, isModel) in kvp.Value)
                            {
                                double[] refInsPt = ReadPoint3d(blockRef);
                                double   scaleX   = Convert.ToDouble(blockRef.XScaleFactor);
                                double   scaleY   = Convert.ToDouble(blockRef.YScaleFactor);
                                double   refRot   = Convert.ToDouble(blockRef.Rotation);

                                double localX = subOrigin[0] * scaleX;
                                double localY = subOrigin[1] * scaleY;
                                double finalX, finalY;

                                if (Math.Abs(refRot) < 1e-6)
                                {
                                    finalX = refInsPt[0] + localX;
                                    finalY = refInsPt[1] + localY;
                                }
                                else
                                {
                                    double cos = Math.Cos(refRot);
                                    double sin = Math.Sin(refRot);
                                    finalX = refInsPt[0] + (localX * cos - localY * sin);
                                    finalY = refInsPt[1] + (localX * sin + localY * cos);
                                }

                                double finalWidth  = subWidth  * Math.Abs(scaleX);
                                double finalHeight = subHeight * Math.Abs(scaleY);
                                double finalRot    = (subRot + refRot);
                                finalRot = (finalRot % (2 * Math.PI) + 2 * Math.PI) % (2 * Math.PI);

                                matched.PositionX = finalX;
                                matched.PositionY = finalY;
                                matched.Width     = finalWidth;
                                matched.Height    = finalHeight;
                                matched.Rotation  = finalRot;

                                double finalZ = (refInsPt.Length > 2 ? refInsPt[2] : 0.0)
                                              + (subOrigin.Length > 2 ? subOrigin[2] : 0.0);

                                matches.Add(new RasterEntityMatch
                                {
                                    Info         = matched,
                                    Entity       = subEnt,
                                    Layout       = targetLayout,
                                    IsModelSpace = false,
                                    InsertionPt  = new double[] { finalX, finalY, finalZ },
                                    Width        = finalWidth,
                                    Height       = finalHeight,
                                    Rotation     = finalRot,
                                    Layer        = (string)subEnt.Layer,
                                    EntityName   = entityName,
                                    BlockDef     = blkDef
                                });
                            }
                        }
                        catch { }
                    }
                }

                // ── Phase 3: Fallback ONLY IF any images remain unmatched ──
                if (matches.Count < images.Count)
                {
                    logger?.Invoke($"Checking Model Space for remaining unmatched images ({matches.Count}/{images.Count} matched so far)…");
                    try
                    {
                        dynamic modelSpace = doc.ModelSpace;
                        int mCnt = modelSpace.Count;
                        for (int ei = 0; ei < mCnt && matches.Count < images.Count; ei++)
                        {
                            try
                            {
                                dynamic ent = modelSpace.Item(ei);
                                if (((string)ent.ObjectName).Equals("AcDbRasterImage", StringComparison.OrdinalIgnoreCase))
                                {
                                    string entityImageFile = (string)ent.ImageFile;
                                    string entityName = (string)ent.Name;
                                    DwgImageInfo? matched = ResolveImageInfo(byName, images, entityImageFile, entityName);
                                    if (matched != null && !matches.Exists(m => m.Entity == ent))
                                    {
                                        if (TryGetRasterProperties(ent, out double[] org, out double comWidth, out double comHeight, out double comRot))
                                        {
                                            matches.Add(new RasterEntityMatch
                                            {
                                                Info         = matched,
                                                Entity       = ent,
                                                Layout       = layouts.Item("Model"),
                                                IsModelSpace = true,
                                                InsertionPt  = org,
                                                Width        = comWidth,
                                                Height       = comHeight,
                                                Rotation     = comRot,
                                                Layer        = (string)ent.Layer,
                                                EntityName   = entityName,
                                                BlockDef     = null
                                            });
                                        }
                                    }
                                }
                            }
                            catch { }
                        }
                    }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                logger?.Invoke($"Warning scanning entities: {ex.Message}");
            }

            return matches;
        }

        /// <summary>
        /// Retrieves the actual DWG drawing-unit geometric extents (width, height, lower-left origin)
        /// of an AcDbRasterImage entity using AutoCAD's GetBoundingBox, falling back to ScaleFactor.
        /// Does NOT use pixel dimensions directly.
        /// </summary>
        private static bool TryGetEntityDwgExtents(
            dynamic ent,
            out double minX,
            out double minY,
            out double minZ,
            out double width,
            out double height)
        {
            minX = 0; minY = 0; minZ = 0; width = 0; height = 0;
            try
            {
                object minPtObj = null!;
                object maxPtObj = null!;
                ent.GetBoundingBox(out minPtObj, out maxPtObj);

                if (minPtObj is Array minArr && maxPtObj is Array maxArr && minArr.Length >= 2 && maxArr.Length >= 2)
                {
                    minX = Convert.ToDouble(minArr.GetValue(0));
                    minY = Convert.ToDouble(minArr.GetValue(1));
                    minZ = minArr.Length > 2 ? Convert.ToDouble(minArr.GetValue(2)) : 0.0;

                    double maxX = Convert.ToDouble(maxArr.GetValue(0));
                    double maxY = Convert.ToDouble(maxArr.GetValue(1));

                    width  = Math.Abs(maxX - minX);
                    height = Math.Abs(maxY - minY);

                    if (width > 1e-4 && height > 1e-4)
                        return true;
                }
            }
            catch { }

            // Fallback: Calculate from Origin and ScaleFactor * Width/Height
            try
            {
                double[] org = ReadPoint3d(ent);
                minX = org[0];
                minY = org[1];
                minZ = org[2];

                double scale = 1.0;
                try { scale = Convert.ToDouble(ent.ScaleFactor); } catch { }
                width  = Convert.ToDouble(ent.Width) * scale;
                height = Convert.ToDouble(ent.Height) * scale;

                return width > 1e-4 && height > 1e-4;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Reads the true geometric properties of an AcDbRasterImage entity:
        /// insertion origin (local to its container), true drawing-unit ImageWidth and ImageHeight,
        /// and rotation angle in radians. Uses the AutoCAD COM ImageWidth/ImageHeight properties
        /// which correctly reflect scale-adjusted drawing units without transposing on rotation.
        /// </summary>
        private static bool TryGetRasterProperties(
            dynamic ent,
            out double[] origin,
            out double imageWidth,
            out double imageHeight,
            out double rotation)
        {
            origin      = new double[] { 0, 0, 0 };
            imageWidth  = 0;
            imageHeight = 0;
            rotation    = 0;

            try
            {
                origin = ReadPoint3d(ent);

                // ImageWidth / ImageHeight return true drawing-unit size regardless of rotation
                try { imageWidth  = Convert.ToDouble(ent.ImageWidth);  } catch { }
                try { imageHeight = Convert.ToDouble(ent.ImageHeight); } catch { }
                try { rotation    = Convert.ToDouble(ent.Rotation);    } catch { }

                if (imageWidth > 1e-4 && imageHeight > 1e-4)
                    return true;
            }
            catch { }

            // Fallback 1: GetBoundingBox (correct when rotation == 0; approximate otherwise)
            try
            {
                object minPtObj = null!;
                object maxPtObj = null!;
                ent.GetBoundingBox(out minPtObj, out maxPtObj);

                if (minPtObj is Array minArr && maxPtObj is Array maxArr && minArr.Length >= 2 && maxArr.Length >= 2)
                {
                    double bw = Math.Abs(Convert.ToDouble(maxArr.GetValue(0)) - Convert.ToDouble(minArr.GetValue(0)));
                    double bh = Math.Abs(Convert.ToDouble(maxArr.GetValue(1)) - Convert.ToDouble(minArr.GetValue(1)));

                    // If rotated near 90/270 degrees the AABB transposes width and height — un-swap it
                    double normRot = (rotation % Math.PI + Math.PI) % Math.PI;
                    if (Math.Abs(normRot - Math.PI / 2) < 0.15) { imageWidth = bh; imageHeight = bw; }
                    else                                          { imageWidth = bw; imageHeight = bh; }

                    if (imageWidth > 1e-4 && imageHeight > 1e-4)
                        return true;
                }
            }
            catch { }

            // Fallback 2: Origin + ScaleFactor * pixel dimensions
            try
            {
                double scale = 1.0;
                try { scale = Convert.ToDouble(ent.ScaleFactor); } catch { }
                imageWidth  = Convert.ToDouble(ent.Width)  * scale;
                imageHeight = Convert.ToDouble(ent.Height) * scale;
                return imageWidth > 1e-4 && imageHeight > 1e-4;
            }
            catch { return false; }
        }

        private static DwgImageInfo? ResolveImageInfo(
            Dictionary<string, DwgImageInfo> byName,
            IReadOnlyList<DwgImageInfo> images,
            string entityImageFile,
            string entityName)
        {
            if (byName.TryGetValue(Path.GetFileNameWithoutExtension(entityImageFile), out var match)) return match;
            if (byName.TryGetValue(Path.GetFileName(entityImageFile),                 out match)) return match;
            if (byName.TryGetValue(entityName,                                        out match)) return match;

            foreach (var img in images)
            {
                string iName = Path.GetFileNameWithoutExtension(img.ImagePath);
                if (iName.Equals(entityName, StringComparison.OrdinalIgnoreCase) ||
                    entityName.IndexOf(iName, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    iName.IndexOf(entityName, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return img;
                }

                var numMatches = Regex.Matches(entityName, @"\d{6,}");
                foreach (Match m in numMatches)
                {
                    if (img.ImagePath.IndexOf(m.Value, StringComparison.OrdinalIgnoreCase) >= 0)
                        return img;
                }
            }

            if (images.Count == 1) return images[0];

            return null;
        }

        private static double[] ReadPoint3d(dynamic ent)
        {
            var pt = new double[3];
            Array? arr = null;

            try { arr = (Array)ent.Origin; } catch { }
            if (arr == null)
                try { arr = (Array)ent.InsertionPoint; } catch { }

            if (arr != null && arr.Length >= 2)
            {
                pt[0] = Convert.ToDouble(arr.GetValue(0));
                pt[1] = Convert.ToDouble(arr.GetValue(1));
                pt[2] = arr.Length > 2 ? Convert.ToDouble(arr.GetValue(2)) : 0.0;
            }

            return pt;
        }

        private static void AddIfAbsent(Dictionary<string, DwgImageInfo> dict, string key, DwgImageInfo value)
        {
            if (!string.IsNullOrWhiteSpace(key) && !dict.ContainsKey(key))
                dict[key] = value;
        }

        // ─────────────────────────────────────────────────────────────────────────────
        //  Step 2 — Embed one image as an OLE frame
        // ─────────────────────────────────────────────────────────────────────────────

        private bool EmbedImageAsOle(dynamic doc, RasterEntityMatch match, Bitmap bmp, Action<string>? logger)
        {
            try
            {
                // ── Switch to correct space ──
                try { doc.ActiveLayout = match.Layout; } catch { }
                if (!match.IsModelSpace)
                {
                    // Force into true paper space (not a floating model-space viewport).
                    // Setting TILEMODE=0 then sending _PSPACE is the only reliable way via COM.
                    try { doc.SetVariable("TILEMODE", 0); } catch { }
                    try { doc.SendCommand("_PSPACE\n");   } catch { }
                    try { doc.ActiveSpace = 0; }           catch { }
                }
                else
                {
                    try { doc.SetVariable("TILEMODE", 1); } catch { }
                    try { doc.ActiveSpace = 1; }           catch { }
                }

                // Wait for layout switch to settle (space-switching is async in AutoCAD).
                WaitForIdle(doc, 20_000);
                PumpingWait(150); // extra settle so the block reference list is current

                // Disable OSMODE so PASTECLIP is not deflected by snap
                int prevOsmode = 0;
                try { prevOsmode = Convert.ToInt32(doc.GetVariable("OSMODE")); } catch { }
                try { doc.SetVariable("OSMODE",  0); } catch { }
                try { doc.SetVariable("NOMUTT",  1); } catch { } // suppress AutoCAD dialog noise
                try { doc.SetVariable("FILEDIA", 0); } catch { }

                dynamic block   = match.Layout.Block;
                dynamic? newOle = null;

                // ── Retry loop (up to 5 attempts with exponential back-off) ──
                // Each attempt: set clipboard → SendCommand PASTECLIP → wait up to 12 s for new OLE entity.
                // After a failed attempt we drain CMDNAMES (wait for AutoCAD idle) then back off.
                for (int attempt = 1; attempt <= 5 && newOle == null; attempt++)
                {
                    // Exponential back-off before clipboard set (except first attempt)
                    if (attempt > 1)
                    {
                        int backOffMs = 300 * (1 << (attempt - 2)); // 300, 600, 1200, 2400
                        logger?.Invoke($"  Back-off {backOffMs} ms before attempt {attempt}…");
                        WaitForIdle(doc, 15_000);
                        PumpingWait(backOffMs);
                    }

                    if (!SetClipboardImage(bmp))
                    {
                        logger?.Invoke($"  Clipboard set failed on attempt {attempt}.");
                        PumpingWait(500);
                        continue;
                    }

                    // Small settle time so AutoCAD's clipboard listener is ready
                    PumpingWait(200);

                    int cntBefore = block.Count;

                    // Always paste at 0,0 — reliable even for negative drawing coordinates.
                    // We move the OLE to the correct position afterwards.
                    doc.SendCommand("_PASTECLIP\n0,0\n");

                    // ── Phase A: Wait for CMDNAMES to go empty (PASTECLIP finished) ──
                    // PASTECLIP is asynchronous; the entity appears only after AutoCAD
                    // finishes the command. We wait up to 12 s for idle.
                    WaitForIdle(doc, 12_000);

                    // ── Phase B: Scan for the new OLE entity ──
                    // Poll for up to 12 s in case entity creation is slightly delayed.
                    var sw = Stopwatch.StartNew();
                    while (sw.ElapsedMilliseconds < 12_000 && newOle == null)
                    {
                        PumpingWait(100);
                        int cntAfter = block.Count;
                        if (cntAfter > cntBefore)
                        {
                            for (int i = cntAfter - 1; i >= cntBefore; i--)
                            {
                                try
                                {
                                    dynamic ent     = block.Item(i);
                                    string  objName = (string)ent.ObjectName;
                                    if (objName.IndexOf("Ole", StringComparison.OrdinalIgnoreCase) >= 0)
                                    {
                                        newOle = ent;
                                        break;
                                    }
                                }
                                catch { }
                            }
                        }
                    }

                    if (newOle == null && attempt < 5)
                    {
                        logger?.Invoke($"  PASTECLIP attempt {attempt} yielded no OLE entity; retrying…");
                    }
                }

                // Restore OSMODE
                try { doc.SetVariable("OSMODE", prevOsmode); } catch { }

                if (newOle == null)
                {
                    logger?.Invoke("  AutoCAD did not create an AcDbOle2Frame entity from PASTECLIP.");
                    return false;
                }

                // ── Set exact dimensions (size first, then position) ──
                try { newOle.LockAspectRatio = false; } catch { }
                try { newOle.Width  = match.Width;  } catch { }
                try { newOle.Height = match.Height; } catch { }

                // ── Move to target insertion point ──
                double[] targetPt = new double[] { match.InsertionPt[0], match.InsertionPt[1], match.InsertionPt[2] };
                try { newOle.InsertionPoint = targetPt; } catch { }

                // Verify the move landed correctly; if not, use Move() instead
                try
                {
                    double[] currentPt = ReadOleInsertionPoint(newOle);
                    if (Math.Abs(currentPt[0] - targetPt[0]) > 1e-3 || Math.Abs(currentPt[1] - targetPt[1]) > 1e-3)
                    {
                        newOle.Move(currentPt, targetPt);
                    }
                }
                catch { }

                // ── Apply rotation ──
                if (Math.Abs(match.Rotation) > 1e-6)
                {
                    try { newOle.Rotate(targetPt, match.Rotation); } catch { }
                }

                // ── Apply layer ──
                if (!string.IsNullOrEmpty(match.Layer))
                    try { newOle.Layer = match.Layer; } catch { }

                // ── Delete original AcDbRasterImage ──
                try { match.Entity.Delete(); }
                catch (Exception ex)
                {
                    logger?.Invoke($"  Warning: could not delete raster entity '{match.EntityName}': {ex.Message}");
                }

                // ── Clean image definitions from ACAD_IMAGE_DICT ──
                RemoveImageDictionaryEntry(doc, match.EntityName);
                if (!string.IsNullOrEmpty(match.Info.ImageName))
                    RemoveImageDictionaryEntry(doc, match.Info.ImageName);
                string fileName = Path.GetFileNameWithoutExtension(match.Info.ImagePath);
                RemoveImageDictionaryEntry(doc, fileName);

                logger?.Invoke($"  '{match.EntityName}' replaced. OLE at ({targetPt[0]:F2},{targetPt[1]:F2}) [{match.Width:F2} x {match.Height:F2}, rot={match.Rotation:F4} rad].");
                return true;
            }
            catch (Exception ex)
            {
                logger?.Invoke($"  Error in EmbedImageAsOle: {ex.Message}");
                return false;
            }
        }

        private static double[] ReadOleInsertionPoint(dynamic oleEntity)
        {
            var pt = new double[3];
            Array? arr = null;
            try { arr = (Array)oleEntity.InsertionPoint; } catch { }
            if (arr == null)
                try { arr = (Array)oleEntity.Origin; } catch { }

            if (arr != null && arr.Length >= 2)
            {
                pt[0] = Convert.ToDouble(arr.GetValue(0));
                pt[1] = Convert.ToDouble(arr.GetValue(1));
                pt[2] = arr.Length > 2 ? Convert.ToDouble(arr.GetValue(2)) : 0.0;
            }
            return pt;
        }

        private static void RemoveImageDictionaryEntry(dynamic doc, string imageName)
        {
            if (string.IsNullOrWhiteSpace(imageName)) return;

            try
            {
                dynamic dict = doc.Dictionaries.Item("ACAD_IMAGE_DICT");
                if (dict != null)
                {
                    dict.Remove(imageName);
                }
            }
            catch { }
        }

        // ─────────────────────────────────────────────────────────────────────────────
        //  Clipboard helper
        // ─────────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// Prepares an image for AutoCAD OLE embedding by rendering it onto an opaque 24-bit RGB
        /// canvas with a pure white background. This completely prevents transparent PNG/TIFF/GIF
        /// images (such as black logos on transparent backgrounds) from rendering as solid black
        /// boxes in AutoCAD, which lacks alpha-channel blending for OLE2 objects.
        /// Also scales down excessively large images to prevent clipboard and COM stalls.
        /// </summary>
        private static Bitmap? PrepareOpaqueBitmapForOle(string imagePath, Action<string>? logger = null)
        {
            if (!File.Exists(imagePath)) return null;

            try
            {
                using var fs = new FileStream(imagePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var raw = new Bitmap(fs);

                const int maxDimension = 2560;
                int targetW = raw.Width;
                int targetH = raw.Height;
                if (targetW > maxDimension || targetH > maxDimension)
                {
                    double ratio = (double)maxDimension / Math.Max(targetW, targetH);
                    targetW = Math.Max(1, (int)Math.Round(targetW * ratio));
                    targetH = Math.Max(1, (int)Math.Round(targetH * ratio));
                    logger?.Invoke($"  Rescaling oversized image ({raw.Width}x{raw.Height}) to ({targetW}x{targetH}) for fast OLE transfer.");
                }

                var opaqueBmp = new Bitmap(targetW, targetH, PixelFormat.Format24bppRgb);

                if (raw.HorizontalResolution > 1 && raw.VerticalResolution > 1)
                {
                    try { opaqueBmp.SetResolution(raw.HorizontalResolution, raw.VerticalResolution); } catch { }
                }

                using (var g = Graphics.FromImage(opaqueBmp))
                {
                    g.Clear(System.Drawing.Color.White);
                    g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceOver;
                    g.CompositingQuality = System.Drawing.Drawing2D.CompositingQuality.HighQuality;
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
                    g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;

                    g.DrawImage(raw, new System.Drawing.Rectangle(0, 0, targetW, targetH), 0, 0, raw.Width, raw.Height, GraphicsUnit.Pixel);
                }

                return opaqueBmp;
            }
            catch (Exception ex)
            {
                logger?.Invoke($"  Failed to prepare bitmap for '{Path.GetFileName(imagePath)}': {ex.Message}");
                return null;
            }
        }

        private static bool SetClipboardImage(Bitmap bmp)
        {
            // Always use a dedicated STA thread for clipboard operations.
            // Calling clipboard APIs on Revit's own STA thread risks re-entrancy;
            // using a separate thread and pumping-joining avoids COM context deadlock.
            bool ok = false;
            void Core()
            {
                // Up to 8 retries with 150 ms gap — clipboard can be locked by AutoCAD
                // or antivirus during a large batch run.
                for (int i = 0; i < 8 && !ok; i++)
                {
                    try
                    {
                        System.Windows.Forms.Clipboard.Clear();
                        Thread.Sleep(50); // tiny settle so previous holder releases
                        System.Windows.Forms.Clipboard.SetImage(bmp);
                        ok = true;
                    }
                    catch { Thread.Sleep(150); }
                }
            }

            var sta = new Thread(Core);
            sta.SetApartmentState(ApartmentState.STA);
            sta.IsBackground = true;
            sta.Start();
            // Pump the current STA while we wait for the clipboard thread to finish.
            // Use 10 s — large bitmaps (>2560 px scaled) can take several seconds to
            // serialise to the clipboard in a busy Revit session.
            PumpingJoin(sta, 10_000);

            return ok;
        }

        // ─────────────────────────────────────────────────────────────────────────────
        //  AutoCAD COM lifecycle
        // ─────────────────────────────────────────────────────────────────────────────

        [DllImport("oleaut32.dll", PreserveSig = false)]
        private static extern void GetActiveObject(ref Guid rclsid, IntPtr pvReserved, [MarshalAs(UnmanagedType.IUnknown)] out object ppunk);

        [DllImport("ole32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        private static extern void CLSIDFromProgID(string lpszProgID, out Guid lpclsid);

        private static object? TryGetActiveObject(string progId)
        {
            try
            {
                CLSIDFromProgID(progId, out Guid clsid);
                GetActiveObject(ref clsid, IntPtr.Zero, out object obj);
                return obj;
            }
            catch
            {
                return null;
            }
        }

        private void EnsureAutoCadConnected(Action<string>? logger = null)
        {
            if (_acadApp != null) return;

            if (!AutoCadAvailabilityService.IsAvailable(out _, out string progId))
            {
                logger?.Invoke("AutoCAD is not detected on this system.");
                return;
            }

            // 1. First attempt to attach to an ALREADY RUNNING AutoCAD instance
            string[] candidateProgIds = { progId, "AutoCAD.Application.26", "AutoCAD.Application.25", "AutoCAD.Application.24", "AutoCAD.Application" };
            foreach (var p in candidateProgIds)
            {
                try
                {
                    dynamic? activeApp = TryGetActiveObject(p);
                    if (activeApp != null)
                    {
                        var _ = activeApp.Documents.Count;
                        _acadApp = activeApp;
                        _startedNewInstance = false;
                        TryCaptureProcess();
                        logger?.Invoke($"Connected to running AutoCAD instance ({p}).");
                        return;
                    }
                }
                catch { }
            }

            // 2. Launch new instance if none running
            Type? acadType = Type.GetTypeFromProgID(progId);
            if (acadType == null)
            {
                logger?.Invoke($"Could not get COM Type for ProgID '{progId}'.");
                return;
            }

            logger?.Invoke("Starting AutoCAD engine for OLE embedding…");
            _acadApp            = Activator.CreateInstance(acadType);
            _startedNewInstance = true;

            if (_acadApp == null) return;

            // Visible and Normal window state are required for PASTECLIP to access clipboard
            try { _acadApp.Visible = true; } catch { }
            try { _acadApp.WindowState = 1; /* acNorm */ } catch { }

            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 30_000)
            {
                try
                {
                    var _ = _acadApp.Documents.Count;
                    TryCaptureProcess();
                    logger?.Invoke($"AutoCAD engine ready after {sw.ElapsedMilliseconds} ms.");

                    // After a recycle, AutoCAD's COM server reports Documents.Count healthy but its
                    // DCOM endpoint for opening files (Documents.Open) can still be mid-registration.
                    // Give it an extra 2 s settle time to avoid the 0x800706BA RPC_SERVER_UNAVAILABLE
                    // error on the very first Documents.Open call after a fresh launch.
                    if (_justRecycled)
                    {
                        _justRecycled = false;
                        logger?.Invoke("AutoCAD post-recycle settle: waiting 2000 ms for DCOM registration…");
                        PumpingWait(2000);
                    }
                    return;
                }
                catch
                {
                    PumpingWait(100);
                }
            }

            _justRecycled = false;
            TryCaptureProcess();
            logger?.Invoke("Warning: AutoCAD startup timed out — proceeding anyway.");
        }

        private void TryCaptureProcess()
        {
            try
            {
                if (_acadApp != null)
                {
                    long hwnd = 0;
                    try { hwnd = Convert.ToInt64(_acadApp.HWND); } catch { }
                    if (hwnd != 0)
                    {
                        GetWindowThreadProcessId((IntPtr)hwnd, out uint pid);
                        if (pid != 0)
                        {
                            _acadProcess = Process.GetProcessById((int)pid);
                            return;
                        }
                    }
                }
            }
            catch { }

            try
            {
                var procs = Process.GetProcessesByName("acad");
                if (procs.Length == 1)
                {
                    _acadProcess = procs[0];
                }
                else
                {
                    foreach (var p in procs)
                    {
                        try { p.Dispose(); } catch { }
                    }
                }
            }
            catch { }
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
                PumpingWait(60);
            }
        }

        /// <summary>
        /// Sleeps for <paramref name="ms"/> milliseconds while continuously pumping
        /// Windows messages on the current STA thread. This prevents COM
        /// ContextSwitchDeadlock when called from Revit's STA UI thread.
        /// </summary>
        private static void PumpingWait(int ms)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms)
            {
                try { System.Windows.Forms.Application.DoEvents(); } catch { }
                int remaining = (int)(ms - sw.ElapsedMilliseconds);
                if (remaining > 0)
                    Thread.Sleep(Math.Min(15, remaining));
            }
        }

        /// <summary>
        /// Joins a thread while pumping messages so the STA message loop stays alive.
        /// </summary>
        private static void PumpingJoin(Thread t, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            while (t.IsAlive && sw.ElapsedMilliseconds < timeoutMs)
            {
                try { System.Windows.Forms.Application.DoEvents(); } catch { }
                Thread.Sleep(15);
            }
        }

        private static void ReleaseComObject<T>(ref T? obj) where T : class
        {
            if (object.ReferenceEquals(obj, null)) return;
            object? o = obj;
            obj = null;
            if (o == null) return;
            try
            {
                if (Marshal.IsComObject(o))
                {
                    Marshal.FinalReleaseComObject(o);
                }
            }
            catch { }
        }

        // ─────────────────────────────────────────────────────────────────────────────
        //  IDisposable
        // ─────────────────────────────────────────────────────────────────────────────

        public void Dispose()
        {
            if (_isDisposed) return;
            _isDisposed = true;

            if (!object.ReferenceEquals(_acadApp, null))
            {
                object? app = _acadApp;
                _acadApp = null;

                if (_startedNewInstance && !object.ReferenceEquals(app, null))
                {
                    try { ((dynamic)app).Quit(); }
                    catch { }
                }

                if (!object.ReferenceEquals(app, null))
                {
                    try
                    {
                        if (Marshal.IsComObject(app))
                        {
                            Marshal.FinalReleaseComObject(app);
                        }
                    }
                    catch { }
                }
            }

            try
            {
                if (_acadProcess != null)
                {
                    if (!_acadProcess.HasExited && _startedNewInstance)
                    {
                        if (!_acadProcess.WaitForExit(2000))
                        {
                            try { _acadProcess.Kill(); } catch { }
                        }
                    }
                    _acadProcess.Dispose();
                }
            }
            catch { }
            _acadProcess = null;

            GC.Collect();
        }
    }

    // ─────────────────────────────────────────────────────────────────────────────
    //  COM Message Filter to automatically retry busy COM calls
    // ─────────────────────────────────────────────────────────────────────────────

    [ComImport, Guid("00000016-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IOleMessageFilter
    {
        [PreserveSig]
        int HandleInComingCall(int dwCallType, IntPtr htaskCaller, int dwTickCount, IntPtr lpInterfaceInfo);

        [PreserveSig]
        int RetryRejectedCall(IntPtr htaskCallee, int dwTickCount, int dwRejectType);

        [PreserveSig]
        int MessagePending(IntPtr htaskCallee, int dwTickCount, int dwPendingType);
    }

    internal class ComMessageFilter : IOleMessageFilter, IDisposable
    {
        private IOleMessageFilter? _previousFilter;
        private bool _registered;

        public static IDisposable TryRegister()
        {
            if (Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
                return new NullDisposable();

            var filter = new ComMessageFilter();
            try
            {
                int hr = CoRegisterMessageFilter(filter, out filter._previousFilter);
                filter._registered = (hr >= 0);
            }
            catch
            {
                filter._registered = false;
            }
            return filter;
        }

        public void Dispose()
        {
            if (!_registered) return;
            _registered = false;
            try { CoRegisterMessageFilter(_previousFilter, out _); } catch { }
        }

        public int HandleInComingCall(int dwCallType, IntPtr htaskCaller, int dwTickCount, IntPtr lpInterfaceInfo) => 0;

        public int RetryRejectedCall(IntPtr htaskCallee, int dwTickCount, int dwRejectType)
        {
            if (dwRejectType == 2) return 500; // SERVERCALL_RETRYLATER -> retry in 500ms
            return -1;
        }

        public int MessagePending(IntPtr htaskCallee, int dwTickCount, int dwPendingType) => 2; // PENDINGMSG_WAITDEFPROCESS

        [DllImport("ole32.dll")]
        private static extern int CoRegisterMessageFilter(IOleMessageFilter? lpMessageFilter, out IOleMessageFilter? lplpMessageFilter);
    }

    internal sealed class NullDisposable : IDisposable
    {
        public void Dispose() { }
    }
}

