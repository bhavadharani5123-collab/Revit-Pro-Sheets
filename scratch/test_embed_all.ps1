Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$srcDir = 'C:\Users\jse2513\AppData\Local\Temp\42e65959-55e0-483f-9673-c668dac539a5\ProSheets\Jobs\Job_C5132-SDW-2WR5454-WP_7ec0ac561e15408f8ec0b9806afff411\Export'
$srcDwg = Join-Path $srcDir 'C5132-SDW-2WR5454-WP-2GF3078 - WATER SUPPLY LAYOUT - GROUND LEVEL BUILDINGS - AW 38.dwg'
$testDwg = 'C:\JSE_CSharp_Projects\Pro_Sheets\scratch\test_embed_all.dwg'
Copy-Item $srcDwg $testDwg -Force

$acad = [Activator]::CreateInstance([Type]::GetTypeFromProgID('AutoCAD.Application'))
$acad.Visible = $true
$acad.WindowState = 1
Start-Sleep -Seconds 3

# Wait for AutoCAD ready
$ready = $false
for ($i = 0; $i -lt 20; $i++) {
    try { $null = $acad.Documents.Count; $ready = $true; break } catch { Start-Sleep -Milliseconds 500 }
}

$doc = $null
for ($i = 0; $i -lt 20; $i++) {
    try { $doc = $acad.Documents.Open($testDwg, $false); if ($doc) { break } } catch { Start-Sleep -Milliseconds 500 }
}

if (-not $doc) {
    Write-Host "FAILED TO OPEN DOC"
    exit 1
}
Write-Host "DWG opened successfully"
Start-Sleep -Seconds 2

# Switch to Layout1 Paper Space
$doc.SendCommand("_TILEMODE 0`n_PSPACE`n")
Start-Sleep -Seconds 2

$lay = $null
for ($i = 0; $i -lt $doc.Layouts.Count; $i++) {
    $l = $doc.Layouts.Item($i)
    if ($l.Name -ne 'Model' -and $l.Block.Count -gt 0) { $lay = $l; break }
}
Write-Host "Target Layout: $($lay.Name)"
$blk = $lay.Block

$images = Get-ChildItem $srcDir -Filter '*.jpg'

# Collect sub-rasters from blocks
$rasterItems = @()
for ($e = 0; $e -lt $blk.Count; $e++) {
    try {
        $ent = $blk.Item($e)
        if ($ent.ObjectName -eq 'AcDbBlockReference') {
            $bDef = $doc.Blocks.Item($ent.Name)
            $refIns = $ent.InsertionPoint
            $refSx  = $ent.XScaleFactor
            $refSy  = $ent.YScaleFactor
            for ($s = 0; $s -lt $bDef.Count; $s++) {
                $sub = $bDef.Item($s)
                if ($sub.ObjectName -eq 'AcDbRasterImage') {
                    $rasterItems += [PSCustomObject]@{
                        Sub = $sub
                        Name = $sub.Name
                        ImageFile = $sub.ImageFile
                        Origin = $sub.Origin
                        Width = $sub.Width
                        Height = $sub.Height
                        ImageWidth = $sub.ImageWidth
                        ImageHeight = $sub.ImageHeight
                        ScaleFactor = $sub.ScaleFactor
                        Rotation = $sub.Rotation
                        BlockIns = $refIns
                        ScaleX = $refSx
                        ScaleY = $refSy
                    }
                }
            }
        }
    } catch {}
}

Write-Host "Found $($rasterItems.Count) sub-raster items in block references"

foreach ($item in $rasterItems) {
    Write-Host "`n----------------------------------------"
    Write-Host "Item: $($item.Name)"
    Write-Host "  Origin: ($($item.Origin[0]), $($item.Origin[1]))"
    Write-Host "  ImgPx: $($item.Width)x$($item.Height)"
    Write-Host "  ImageWidth/Height: $($item.ImageWidth) x $($item.ImageHeight)"
    Write-Host "  ScaleFactor: $($item.ScaleFactor)"
    Write-Host "  Rotation: $($item.Rotation)"

    # Find matching jpg
    $matched = $images | Where-Object { $_.BaseName -eq $item.Name -or $item.Name -like ('*' + $_.BaseName + '*') } | Select-Object -First 1
    if (-not $matched) {
        Write-Host "  ERROR: No image file matched!"
        continue
    }
    Write-Host "  Matched file: $($matched.Name)"

    # Compute target placement
    # Drawing unit dimensions:
    $targetW = $item.ImageWidth * [Math]::Abs($item.ScaleX)
    $targetH = $item.ImageHeight * [Math]::Abs($item.ScaleY)
    $targetX = $item.BlockIns[0] + $item.Origin[0] * $item.ScaleX
    $targetY = $item.BlockIns[1] + $item.Origin[1] * $item.ScaleY
    Write-Host "  Computed Target: W=$targetW, H=$targetH, Ins=($targetX, $targetY)"

    # Load image to clipboard
    $bmp = [System.Drawing.Bitmap]::FromFile($matched.FullName)
    [System.Windows.Forms.Clipboard]::SetImage($bmp)
    Start-Sleep -Milliseconds 400

    $cntBefore = $blk.Count
    $xStr = $targetX.ToString('F4', [System.Globalization.CultureInfo]::InvariantCulture)
    $yStr = $targetY.ToString('F4', [System.Globalization.CultureInfo]::InvariantCulture)
    $coord = "$xStr,$yStr"
    Write-Host "  Pasting at $coord ..."

    # Make sure AutoCAD is idle before paste
    $doc.SendCommand("`003`003_PASTECLIP`n$coord`n")
    Start-Sleep -Seconds 4

    $cntAfter = $blk.Count
    Write-Host "  Block count: $cntBefore -> $cntAfter"
    $newOle = $null
    if ($cntAfter -gt $cntBefore) {
        for ($k = $cntAfter - 1; $k -ge $cntBefore; $k--) {
            try {
                $cand = $blk.Item($k)
                if ($cand.ObjectName -like '*Ole*') { $newOle = $cand; break }
            } catch {}
        }
    }

    if ($newOle) {
        Write-Host "  OLE created! Default: W=$($newOle.Width) H=$($newOle.Height) Ins=($($newOle.InsertionPoint[0]),$($newOle.InsertionPoint[1]))"
        $newOle.LockAspectRatio = $false
        $newOle.Width = $targetW
        $newOle.Height = $targetH
        $targetPt = [double[]]@($targetX, $targetY, 0.0)
        $newOle.InsertionPoint = $targetPt
        Write-Host "  OLE configured: W=$($newOle.Width) H=$($newOle.Height) Ins=($($newOle.InsertionPoint[0]),$($newOle.InsertionPoint[1]))"

        # Delete sub-raster
        try {
            $item.Sub.Delete()
            Write-Host "  Deleted sub-raster"
        } catch {
            Write-Host "  Delete sub-raster error: $($_.Exception.Message)"
        }
    } else {
        Write-Host "  FAILED: No OLE created!"
        Write-Host "  CMDNAMES: $($doc.GetVariable('CMDNAMES'))"
        Write-Host "  LASTPROMPT: $($doc.GetVariable('LASTPROMPT'))"
    }
    $bmp.Dispose()
}

$doc.Save()
Write-Host "`nAll done! Saved."
$doc.Close($false)
$acad.Quit()
