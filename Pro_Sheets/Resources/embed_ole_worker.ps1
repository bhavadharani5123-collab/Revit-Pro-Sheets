Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$logLines = [System.Collections.Generic.List[string]]::new()
function Log { param([string]$msg) $logLines.Add($msg); Write-Host $msg }

$dwgPath      = $args[0]
$resultPath   = $args[1]
$logPath      = $args[2]
$progId       = $args[3]
$sourceDir    = [System.IO.Path]::GetDirectoryName($dwgPath)

Log ('DWG: ' + $dwgPath)
Log ('ProgId hint: ' + $progId)

# ── 1. Connect to running AutoCAD or start new instance ──────────────────────
$acad = $null
$candidateProgIds = @($progId,'AutoCAD.Application.26','AutoCAD.Application.25','AutoCAD.Application.24.3','AutoCAD.Application.24','AutoCAD.Application') |
    Where-Object { -not [string]::IsNullOrWhiteSpace($_) }

foreach ($p in $candidateProgIds) {
    try {
        $acad = [System.Runtime.InteropServices.Marshal]::GetActiveObject($p)
        if ($acad) { Log ('Connected to running AutoCAD: ' + $p); break }
    } catch {}
}

$startedNew = $false
if (-not $acad) {
    foreach ($p in $candidateProgIds) {
        try {
            $t = [Type]::GetTypeFromProgID($p)
            if ($t) {
                $acad = [Activator]::CreateInstance($t)
                if ($acad) { $startedNew = $true; Log ('Started new AutoCAD: ' + $p); break }
            }
        } catch {}
    }
}

if (-not $acad) {
    [System.IO.File]::WriteAllText($resultPath, 'FAIL:Could not connect to or start AutoCAD COM.')
    [System.IO.File]::WriteAllLines($logPath, $logLines)
    exit 1
}

$acad.Visible     = $true
$acad.WindowState = 1

# Wait until AutoCAD COM is fully responsive (up to 90 s for slow machines)
Log 'Waiting for AutoCAD to become responsive...'
$swReady = [System.Diagnostics.Stopwatch]::StartNew()
$ready = $false
while ($swReady.ElapsedMilliseconds -lt 90000 -and -not $ready) {
    try { $null = $acad.Documents.Count; $ready = $true }
    catch { Start-Sleep -Milliseconds 600 }
}
if (-not $ready) {
    [System.IO.File]::WriteAllText($resultPath, 'FAIL:AutoCAD did not become responsive in 90s.')
    [System.IO.File]::WriteAllLines($logPath, $logLines)
    if ($startedNew) { try { $acad.Quit() } catch {} }
    exit 1
}
Log ('AutoCAD ready after ' + [int]$swReady.ElapsedMilliseconds + ' ms.')

# ── 2. Suppress dialogs & prompts for non-interactive operation ───────────────
try { $acad.Preferences.System.SingleDocumentMode = $false } catch {}

# ── 3. Open DWG with retry ───────────────────────────────────────────────────
$doc = $null
$swOpen = [System.Diagnostics.Stopwatch]::StartNew()
while ($swOpen.ElapsedMilliseconds -lt 45000 -and -not $doc) {
    try { $doc = $acad.Documents.Open($dwgPath, $false) }
    catch { Start-Sleep -Milliseconds 1000 }
}
if (-not $doc) {
    [System.IO.File]::WriteAllText($resultPath, 'FAIL:Could not open DWG: ' + $dwgPath)
    [System.IO.File]::WriteAllLines($logPath, $logLines)
    if ($startedNew) { try { $acad.Quit() } catch {} }
    exit 1
}
Log ('DWG opened.')
Start-Sleep -Milliseconds 1500

try { $doc.SetVariable('FILEDIA', 0) } catch {}
try { $doc.SetVariable('CMDDIA',  0) } catch {}
try { $doc.SetVariable('NOMUTT',  1) } catch {}
try { $doc.SetVariable('OSMODE',  0) } catch {}  # disable object snap so PASTECLIP lands at 0,0

# ── Helper: wait for AutoCAD CMDNAMES to be empty (up to $ms milliseconds) ───
function WaitForIdle {
    param([int]$ms = 15000)
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $ms) {
        try {
            $cmds = $doc.GetVariable('CMDNAMES')
            if ([string]::IsNullOrEmpty($cmds)) { return }
        } catch { return }
        Start-Sleep -Milliseconds 80
    }
}

# ── Helper: opaque 24-bit bitmap (white background) — prevents solid-black OLE ──
function PrepareOpaqueBitmap {
    param([string]$imgPath)
    $raw = [System.Drawing.Bitmap]::FromFile($imgPath)
    $maxDim = 2560
    $w = $raw.Width; $h = $raw.Height
    if ($w -gt $maxDim -or $h -gt $maxDim) {
        $ratio = $maxDim / [Math]::Max($w, $h)
        $w = [Math]::Max(1, [int][Math]::Round($w * $ratio))
        $h = [Math]::Max(1, [int][Math]::Round($h * $ratio))
        Log ('  Rescaling to ' + $w + 'x' + $h + ' for OLE transfer.')
    }
    $opaque = [System.Drawing.Bitmap]::new($w, $h, [System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
    if ($raw.HorizontalResolution -gt 1) {
        try { $opaque.SetResolution($raw.HorizontalResolution, $raw.VerticalResolution) } catch {}
    }
    $g = [System.Drawing.Graphics]::FromImage($opaque)
    $g.Clear([System.Drawing.Color]::White)
    $g.CompositingMode    = [System.Drawing.Drawing2D.CompositingMode]::SourceOver
    $g.InterpolationMode  = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.SmoothingMode      = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.PixelOffsetMode    = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.DrawImage($raw, [System.Drawing.Rectangle]::new(0, 0, $w, $h), 0, 0, $raw.Width, $raw.Height, [System.Drawing.GraphicsUnit]::Pixel)
    $g.Dispose()
    $raw.Dispose()
    return $opaque
}

# ── 4. Switch to PaperSpace on the first non-Model layout ────────────────────
$targetLayout = $null
$lCount = $doc.Layouts.Count
for ($li = 0; $li -lt $lCount; $li++) {
    $lay = $doc.Layouts.Item($li)
    if ($lay.Name -ne 'Model' -and $lay.Block.Count -gt 0) { $targetLayout = $lay; break }
}
if (-not $targetLayout) { $targetLayout = $doc.ActiveLayout }

# Switch space reliably
$doc.SendCommand("_TILEMODE 0`n_PSPACE`n")
WaitForIdle -ms 15000
Start-Sleep -Milliseconds 1500

$layoutBlock = $targetLayout.Block
Log ('Layout: ' + $targetLayout.Name + '  count: ' + $layoutBlock.Count)

# ── 5. Collect raster image references from block defs and direct entities ───
$rasterItems = @()
for ($i = 0; $i -lt $layoutBlock.Count; $i++) {
    try {
        $ent = $layoutBlock.Item($i)
        if ($ent.ObjectName -eq 'AcDbBlockReference') {
            try {
                $bDef   = $doc.Blocks.Item($ent.Name)
                $refIns = $ent.InsertionPoint
                $refSx  = $ent.XScaleFactor
                $refSy  = $ent.YScaleFactor
                for ($j = 0; $j -lt $bDef.Count; $j++) {
                    try {
                        $sub = $bDef.Item($j)
                        if ($sub.ObjectName -eq 'AcDbRasterImage') {
                            # Prefer ImageWidth/ImageHeight (true drawing-unit size)
                            $bw = 0; $bh = 0
                            try { $bw = $sub.ImageWidth;  $bh = $sub.ImageHeight } catch {}
                            if ($bw -lt 0.0001 -or $bh -lt 0.0001) {
                                $mn = $null; $mx = $null
                                $sub.GetBoundingBox([ref]$mn, [ref]$mx)
                                $bw = [Math]::Abs($mx[0] - $mn[0]); $bh = [Math]::Abs($mx[1] - $mn[1])
                            }
                            $mn = $null; $mx = $null
                            $sub.GetBoundingBox([ref]$mn, [ref]$mx)
                            $rasterItems += [PSCustomObject]@{
                                Entity    = $sub
                                Name      = $sub.Name
                                ImageFile = $sub.ImageFile
                                X = $refIns[0] + $mn[0] * $refSx
                                Y = $refIns[1] + $mn[1] * $refSy
                                W = $bw * [Math]::Abs($refSx)
                                H = $bh * [Math]::Abs($refSy)
                            }
                        }
                    } catch {}
                }
            } catch {}
        } elseif ($ent.ObjectName -eq 'AcDbRasterImage') {
            $bw = 0; $bh = 0
            try { $bw = $ent.ImageWidth; $bh = $ent.ImageHeight } catch {}
            if ($bw -lt 0.0001 -or $bh -lt 0.0001) {
                $mn = $null; $mx = $null
                $ent.GetBoundingBox([ref]$mn, [ref]$mx)
                $bw = [Math]::Abs($mx[0] - $mn[0]); $bh = [Math]::Abs($mx[1] - $mn[1])
            }
            $mn = $null; $mx = $null
            $ent.GetBoundingBox([ref]$mn, [ref]$mx)
            $rasterItems += [PSCustomObject]@{
                Entity    = $ent
                Name      = $ent.Name
                ImageFile = $ent.ImageFile
                X = $mn[0]; Y = $mn[1]
                W = $bw; H = $bh
            }
        }
    } catch {}
}
Log ('Found ' + $rasterItems.Count + ' raster image(s).')

$availImgs = Get-ChildItem -Path $sourceDir -Recurse -File -ErrorAction SilentlyContinue |
    Where-Object { $_.Extension -match '\.(jpg|jpeg|png|bmp|tif|tiff)$' }
$embeddedCount = 0

# ── 6. Embed each raster as AcDbOle2Frame via PASTECLIP ─────────────────────
foreach ($item in $rasterItems) {
    Log ('Embedding: ' + $item.Name)

    # Resolve image file on disk
    $imgPath = $null
    if ($item.ImageFile -and (Test-Path $item.ImageFile)) {
        $imgPath = $item.ImageFile
    } else {
        foreach ($f in $availImgs) {
            $base = [System.IO.Path]::GetFileNameWithoutExtension($f.Name)
            if ($f.Name -eq $item.Name -or $base -eq $item.Name -or
                $item.Name -like ('*' + $base + '*') -or $base -like ('*' + $item.Name + '*')) {
                $imgPath = $f.FullName; break
            }
        }
    }

    if (-not $imgPath -or -not (Test-Path $imgPath)) {
        Log ('  SKIP: image file not found for ' + $item.Name)
        continue
    }

    # Prepare opaque bitmap (prevents black OLE on transparent PNGs)
    $opaqueBmp = $null
    try { $opaqueBmp = PrepareOpaqueBitmap -imgPath $imgPath }
    catch { Log ('  WARNING: could not load bitmap: ' + $_); continue }

    $newOle = $null
    # Up to 5 attempts with exponential back-off: 300, 600, 1200, 2400 ms
    for ($attempt = 1; $attempt -le 5 -and -not $newOle; $attempt++) {
        if ($attempt -gt 1) {
            $backOff = 300 * [Math]::Pow(2, $attempt - 2)
            Log ('  Back-off ' + $backOff + ' ms before attempt ' + $attempt)
            WaitForIdle -ms 15000
            Start-Sleep -Milliseconds $backOff
        }

        # Set clipboard (up to 8 tries with 150 ms gaps)
        $clipOk = $false
        for ($ci = 0; $ci -lt 8 -and -not $clipOk; $ci++) {
            try {
                [System.Windows.Forms.Clipboard]::Clear()
                Start-Sleep -Milliseconds 60
                [System.Windows.Forms.Clipboard]::SetImage($opaqueBmp)
                $clipOk = $true
            } catch { Start-Sleep -Milliseconds 150 }
        }
        if (-not $clipOk) {
            Log ('  WARNING: clipboard set failed on attempt ' + $attempt)
            continue
        }
        Start-Sleep -Milliseconds 250  # settle so AutoCAD clipboard listener is ready

        $cntBefore = $layoutBlock.Count
        $doc.SendCommand("_PASTECLIP`n0,0`n")

        # Phase A: wait for PASTECLIP command to finish (CMDNAMES becomes empty)
        WaitForIdle -ms 12000

        # Phase B: scan for new AcDbOle2Frame entity (up to 12 s)
        $swP = [System.Diagnostics.Stopwatch]::StartNew()
        while ($swP.ElapsedMilliseconds -lt 12000 -and -not $newOle) {
            Start-Sleep -Milliseconds 150
            $cntAfter = $layoutBlock.Count
            if ($cntAfter -gt $cntBefore) {
                for ($k = $cntAfter - 1; $k -ge $cntBefore; $k--) {
                    try {
                        $cand = $layoutBlock.Item($k)
                        if ($cand.ObjectName -like '*Ole*') { $newOle = $cand; break }
                    } catch {}
                }
            }
        }

        if (-not $newOle -and $attempt -lt 5) {
            Log ('  Attempt ' + $attempt + ' no OLE entity — retrying...')
        }
    }

    # Dispose opaque bitmap
    try { if ($opaqueBmp) { $opaqueBmp.Dispose() } } catch {}

    if ($newOle) {
        try {
            $newOle.LockAspectRatio = $false
            $newOle.Width           = $item.W
            $newOle.Height          = $item.H
            $newOle.InsertionPoint  = [double[]]@($item.X, $item.Y, 0.0)
        } catch { Log ('  WARNING: could not set OLE properties: ' + $_) }

        try { $item.Entity.Delete() } catch {}
        try { $dict = $doc.Dictionaries.Item('ACAD_IMAGE_DICT'); $dict.Remove($item.Name) } catch {}

        $embeddedCount++
        Log ('  OK: embedded at (' + [Math]::Round($item.X,1) + ',' + [Math]::Round($item.Y,1) + ') [' + [Math]::Round($item.W,1) + 'x' + [Math]::Round($item.H,1) + ']')

        # Inter-image cooldown — lets AutoCAD finish deferred redraws before next PASTECLIP
        Start-Sleep -Milliseconds 400
    } else {
        Log ('  FAILED: no OLE entity created for ' + $item.Name)
    }
}

Log ('Total embedded: ' + $embeddedCount + ' of ' + $rasterItems.Count)

# ── 7. Regen, save, close ────────────────────────────────────────────────────
try { $doc.SendCommand("_REGEN`n") } catch {}
WaitForIdle -ms 15000
Start-Sleep -Milliseconds 1500
$doc.Save()
Log 'DWG saved.'
$doc.Close($false)
if ($startedNew) { try { $acad.Quit() } catch {} }

[System.IO.File]::WriteAllLines($logPath, $logLines)
[System.IO.File]::WriteAllText($resultPath, 'SUCCESS:' + $embeddedCount)
Write-Host 'Embedding worker finished.'
