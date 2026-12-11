Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$exportDir = "C:\Users\jse2513\AppData\Local\Temp\42e65959-55e0-483f-9673-c668dac539a5\ProSheets\Jobs\Job_C5132-SDW-2WR5454-WP_7ec0ac561e15408f8ec0b9806afff411\Export"
$exportDwg = Join-Path $exportDir "C5132-SDW-2WR5454-WP-2GF3078 - WATER SUPPLY LAYOUT - GROUND LEVEL BUILDINGS - AW 38.dwg"
$imgFile = Join-Path $exportDir "AW38_detached-Client-11161446.jpg"

Write-Host "DWG: $exportDwg"
Write-Host "Image: $imgFile"

# Copy DWG to scratch to avoid corrupting original
$testDwg = "C:\JSE_CSharp_Projects\Pro_Sheets\scratch\test_ole_e2e.dwg"
Copy-Item $exportDwg $testDwg -Force
Write-Host "Working copy ready."

# Load image to clipboard  
$bmp = [System.Drawing.Bitmap]::FromFile($imgFile)
[System.Windows.Forms.Clipboard]::SetImage($bmp)

$acad = [Activator]::CreateInstance([Type]::GetTypeFromProgID('AutoCAD.Application'))
$acad.Visible = $true
$acad.WindowState = 1
Start-Sleep -Seconds 3

$doc = $acad.Documents.Open($testDwg, $false)
Start-Sleep -Seconds 4

# Scan for raster images in all layouts (including block defs)
Write-Host "`n=== Scanning layouts ==="
$rasterEnt = $null
$targetLayout = $null
$rasterInBlock = $false

$layouts = $doc.Layouts
for ($i = 0; $i -lt $layouts.Count; $i++) {
    $lay = $layouts.Item($i)
    if ($lay.Name -eq "Model") { continue }
    $blk = $lay.Block
    Write-Host "Layout '$($lay.Name)': $($blk.Count) entities"

    # Direct raster in layout
    for ($e = 0; $e -lt $blk.Count; $e++) {
        try {
            $ent = $blk.Item($e)
            if ($ent.ObjectName -eq "AcDbRasterImage") {
                Write-Host "  RASTER found directly in layout: $($ent.Name)"
                $rasterEnt = $ent; $targetLayout = $lay; $rasterInBlock = $false; break
            }
        } catch {}
    }
    if ($rasterEnt) { break }

    # Raster inside block references on layout
    for ($e = 0; $e -lt $blk.Count; $e++) {
        try {
            $ent = $blk.Item($e)
            if ($ent.ObjectName -eq "AcDbBlockReference") {
                try {
                    $bDef = $doc.Blocks.Item($ent.Name)
                    for ($s = 0; $s -lt $bDef.Count; $s++) {
                        $sub = $bDef.Item($s)
                        if ($sub.ObjectName -eq "AcDbRasterImage" -and $sub.Name -like "*Client*") {
                            Write-Host "  RASTER found in block '$($ent.Name)': $($sub.Name)"
                            $rasterEnt = $sub; $targetLayout = $lay; $rasterInBlock = $true; break
                        }
                    }
                } catch {}
            }
        } catch {}
        if ($rasterEnt) { break }
    }
    if ($rasterEnt) { break }
}

if (-not $rasterEnt) {
    Write-Host "No Client raster entity found."
    $doc.Close($false); $acad.Quit(); $bmp.Dispose()
    exit 1
}

# Get bounding box
$minPt = $null; $maxPt = $null
try {
    $rasterEnt.GetBoundingBox([ref]$minPt, [ref]$maxPt)
    $dwgX = $minPt[0]; $dwgY = $minPt[1]
    $dwgW = $maxPt[0] - $minPt[0]; $dwgH = $maxPt[1] - $minPt[1]
    Write-Host "Raster BBox: X=$dwgX Y=$dwgY W=$dwgW H=$dwgH"
} catch {
    Write-Host "BBox error: $_"; $dwgX = 0.0; $dwgY = 0.0; $dwgW = 50; $dwgH = 30
}

# Switch to correct layout + PAPER SPACE via commands (CRITICAL FIX)
Write-Host "`n=== Switching to paper space via TILEMODE 0 + PSPACE ==="
$doc.ActiveLayout = $targetLayout
Start-Sleep -Seconds 1
$doc.SendCommand("_TILEMODE 0`n")
Start-Sleep -Seconds 2
$doc.SendCommand("_PSPACE`n")
Start-Sleep -Seconds 1

$layoutBlk = $targetLayout.Block
$cntBefore = $layoutBlk.Count
Write-Host "Block count before: $cntBefore"

# Paste
$xStr = $dwgX.ToString('F4', [System.Globalization.CultureInfo]::InvariantCulture)
$yStr = $dwgY.ToString('F4', [System.Globalization.CultureInfo]::InvariantCulture)
$coord = "$xStr,$yStr"
Write-Host "Pasting at: $coord"
[System.Windows.Forms.Clipboard]::SetImage($bmp)   # refresh clipboard
$doc.SendCommand("_PASTECLIP`n$coord`n")
Start-Sleep -Seconds 6

$cntAfter = $layoutBlk.Count
Write-Host "Block count after: $cntAfter"

if ($cntAfter -gt $cntBefore) {
    for ($i = $cntAfter - 1; $i -ge $cntBefore; $i--) {
        try {
            $ent = $layoutBlk.Item($i)
            Write-Host "New entity [$i]: $($ent.ObjectName)"
            if ($ent.ObjectName -match "Ole") {
                Write-Host ""
                Write-Host "==============================================" 
                Write-Host "SUCCESS! AcDbOle2Frame CREATED!"
                Write-Host "  Width:  $($ent.Width)"
                Write-Host "  Height: $($ent.Height)"
                Write-Host "  InsertionPoint: $($ent.InsertionPoint[0]), $($ent.InsertionPoint[1])"
                Write-Host "=============================================="
            }
        } catch {}
    }
} else {
    Write-Host ""
    Write-Host "FAILED - no new entity in layout block"
    Write-Host "CMDNAMES: $($doc.GetVariable('CMDNAMES'))"
    Write-Host "LASTPROMPT: $($doc.GetVariable('LASTPROMPT'))"
}

$doc.Close($false)
$acad.Quit()
$bmp.Dispose()
