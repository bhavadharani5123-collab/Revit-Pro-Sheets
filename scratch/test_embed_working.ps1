Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$srcDir = 'C:\Users\jse2513\AppData\Local\Temp\42e65959-55e0-483f-9673-c668dac539a5\ProSheets\Jobs\Job_C5132-SDW-2WR5454-WP_7ec0ac561e15408f8ec0b9806afff411\Export'
$srcDwg = Join-Path $srcDir 'C5132-SDW-2WR5454-WP-2GF3078 - WATER SUPPLY LAYOUT - GROUND LEVEL BUILDINGS - AW 38.dwg'
$testDwg = 'C:\JSE_CSharp_Projects\Pro_Sheets\scratch\test_embed_working.dwg'
Copy-Item $srcDwg $testDwg -Force

$acad = [Activator]::CreateInstance([Type]::GetTypeFromProgID('AutoCAD.Application'))
$acad.Visible = $true
$acad.WindowState = 1
Start-Sleep -Seconds 2

# Wait for AutoCAD ready
for ($i = 0; $i -lt 15; $i++) {
    try { $null = $acad.Documents.Count; break } catch { Start-Sleep -Milliseconds 500 }
}

$doc = $acad.Documents.Open($testDwg, $false)
Start-Sleep -Seconds 2

try { $doc.SetVariable('FILEDIA', 0) } catch {}
try { $doc.SetVariable('CMDDIA',  0) } catch {}
try { $doc.SetVariable('OSMODE',  0) } catch {}

# Find first non-model layout
$targetLayout = $null
for ($i = 0; $i -lt $doc.Layouts.Count; $i++) {
    $lay = $doc.Layouts.Item($i)
    if ($lay.Name -ne 'Model' -and $lay.Block.Count -gt 0) { $targetLayout = $lay; break }
}
Write-Host "Target Layout: $($targetLayout.Name)"

$doc.ActiveLayout = $targetLayout
Start-Sleep -Seconds 1
$doc.SendCommand("_TILEMODE 0`n_PSPACE`n")
Start-Sleep -Seconds 1

$layoutBlock = $targetLayout.Block

# Collect raster images from block references
$images = Get-ChildItem $srcDir -Filter '*.jpg'
$subRasters = @()

for ($e = 0; $e -lt $layoutBlock.Count; $e++) {
    try {
        $ent = $layoutBlock.Item($e)
        if ($ent.ObjectName -eq 'AcDbBlockReference') {
            $bDef = $doc.Blocks.Item($ent.Name)
            $refIns = $ent.InsertionPoint
            $refSx  = $ent.XScaleFactor
            $refSy  = $ent.YScaleFactor
            $refRot = $ent.Rotation
            for ($s = 0; $s -lt $bDef.Count; $s++) {
                $sub = $bDef.Item($s)
                if ($sub.ObjectName -eq 'AcDbRasterImage') {
                    $subRasters += [PSCustomObject]@{
                        Sub       = $sub
                        Name      = $sub.Name
                        ImageFile = $sub.ImageFile
                        OriginX   = $sub.Origin[0]
                        OriginY   = $sub.Origin[1]
                        ImgW      = $sub.ImageWidth
                        ImgH      = $sub.ImageHeight
                        Rot       = $sub.Rotation
                        BlockInsX = $refIns[0]
                        BlockInsY = $refIns[1]
                        ScaleX    = $refSx
                        ScaleY    = $refSy
                        BlockRot  = $refRot
                    }
                }
            }
        }
    } catch {}
}

Write-Host "Total sub-rasters found: $($subRasters.Count)"

$successCount = 0

foreach ($r in $subRasters) {
    Write-Host "`n--- Embedding: $($r.Name) ---"
    $matched = $images | Where-Object { $_.BaseName -eq $r.Name -or $r.Name -like ('*' + $_.BaseName + '*') } | Select-Object -First 1
    if (-not $matched) {
        Write-Host "  No file matched!"
        continue
    }

    # Transform coordinates
    $lx = $r.OriginX * $r.ScaleX
    $ly = $r.OriginY * $r.ScaleY
    if ([Math]::Abs($r.BlockRot) -gt 1e-6) {
        $cos = [Math]::Cos($r.BlockRot)
        $sin = [Math]::Sin($r.BlockRot)
        $finalX = $r.BlockInsX + ($lx * $cos - $ly * $sin)
        $finalY = $r.BlockInsY + ($lx * $sin + $ly * $cos)
    } else {
        $finalX = $r.BlockInsX + $lx
        $finalY = $r.BlockInsY + $ly
    }

    $finalW = $r.ImgW * [Math]::Abs($r.ScaleX)
    $finalH = $r.ImgH * [Math]::Abs($r.ScaleY)
    $finalRot = $r.Rot + $r.BlockRot

    Write-Host "  Calculated Target: Pos=($([Math]::Round($finalX, 3)), $([Math]::Round($finalY, 3))) Size=($([Math]::Round($finalW, 3)) x $([Math]::Round($finalH, 3))) Rot=$finalRot"

    # Set clipboard
    $bmp = [System.Drawing.Bitmap]::FromFile($matched.FullName)
    [System.Windows.Forms.Clipboard]::SetImage($bmp)
    Start-Sleep -Milliseconds 300

    $newOle = $null
    for ($attempt = 1; $attempt -le 3 -and -not $newOle; $attempt++) {
        $cntBefore = $layoutBlock.Count
        # Paste at 0,0 to avoid OSNAP or coordinate issues
        $doc.SendCommand("_PASTECLIP`n0,0`n")

        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        while ($sw.ElapsedMilliseconds -lt 5000 -and -not $newOle) {
            Start-Sleep -Milliseconds 200
            $cntAfter = $layoutBlock.Count
            if ($cntAfter -gt $cntBefore) {
                for ($k = $cntAfter - 1; $k -ge $cntBefore; $k--) {
                    try {
                        $cand = $layoutBlock.Item($k)
                        if ($cand.ObjectName -like '*Ole*') {
                            $newOle = $cand
                            break
                        }
                    } catch {}
                }
            }
        }

        if (-not $newOle -and $attempt -lt 3) {
            Write-Host "  Retry attempt $attempt..."
            [System.Windows.Forms.Clipboard]::SetImage($bmp)
            Start-Sleep -Milliseconds 500
        }
    }

    $bmp.Dispose()

    if ($newOle) {
        try {
            $newOle.LockAspectRatio = $false
            $newOle.Width           = $finalW
            $newOle.Height          = $finalH
            $targetPt               = [double[]]@($finalX, $finalY, 0.0)
            $newOle.InsertionPoint  = $targetPt

            if ([Math]::Abs($finalRot) -gt 1e-6) {
                $newOle.Rotate($targetPt, $finalRot)
            }

            # Delete the original sub-raster
            try { $r.Sub.Delete() } catch {}
            try {
                $dict = $doc.Dictionaries.Item('ACAD_IMAGE_DICT')
                if ($dict) { $dict.Remove($r.Name) }
            } catch {}

            $successCount++
            Write-Host "  SUCCESS! Embedded OLE at ($([Math]::Round($newOle.InsertionPoint[0], 2)),$([Math]::Round($newOle.InsertionPoint[1], 2))) size=$([Math]::Round($newOle.Width, 2))x$([Math]::Round($newOle.Height, 2))"
        } catch {
            Write-Host "  Error setting properties: $($_.Exception.Message)"
        }
    } else {
        Write-Host "  FAILED: Could not create OLE entity!"
    }
}

Write-Host "`nTotal embedded: $successCount of $($subRasters.Count)"
try { $doc.SendCommand("_REGEN`n") } catch {}
Start-Sleep -Seconds 1
$doc.Save()
$doc.Close($false)
$acad.Quit()
Write-Host "Done!"
