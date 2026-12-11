Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$exportDir = 'C:\Users\jse2513\AppData\Local\Temp\42e65959-55e0-483f-9673-c668dac539a5\ProSheets\Jobs\Job_C5132-SDW-2WR5454-WP_7ec0ac561e15408f8ec0b9806afff411\Export'
$exportDwg = Join-Path $exportDir 'C5132-SDW-2WR5454-WP-2GF3078 - WATER SUPPLY LAYOUT - GROUND LEVEL BUILDINGS - AW 38.dwg'
$testDwg = 'C:\JSE_CSharp_Projects\Pro_Sheets\scratch\test_ole_debug.dwg'
Copy-Item $exportDwg $testDwg -Force

$acad = [Activator]::CreateInstance([Type]::GetTypeFromProgID('AutoCAD.Application'))
$acad.Visible = $true
$acad.WindowState = 1
Start-Sleep -Seconds 2

$doc = $acad.Documents.Open($testDwg, $false)
Start-Sleep -Seconds 3

# Match raster entities as C# does
$images = Get-ChildItem $exportDir -Filter '*.jpg'
Write-Host ('Export folder images count: ' + $images.Count)

$lay = $doc.Layouts.Item('Layout1')
$doc.ActiveLayout = $lay
$doc.SendCommand("_TILEMODE 0`n_PSPACE`n")
Start-Sleep -Seconds 2

$blk = $lay.Block
for ($e = 0; $e -lt $blk.Count; $e++) {
    try {
        $ent = $blk.Item($e)
        if ($ent.ObjectName -eq 'AcDbBlockReference') {
            $bDef = $doc.Blocks.Item($ent.Name)
            for ($s = 0; $s -lt $bDef.Count; $s++) {
                $sub = $bDef.Item($s)
                if ($sub.ObjectName -eq 'AcDbRasterImage') {
                    $rName = $sub.Name
                    Write-Host "`nProcessing Raster: $rName"
                    
                    # Find matching image
                    $matchedImg = $images | Where-Object { $_.BaseName -eq $rName -or $rName -like ('*' + $_.BaseName + '*') } | Select-Object -First 1
                    if (-not $matchedImg) {
                        Write-Host "  NO MATCH FOUND FOR: $rName"
                        continue
                    }
                    Write-Host "  Matched with image: $($matchedImg.Name)"

                    # Bounding box & properties
                    $mn = $null; $mx = $null
                    $sub.GetBoundingBox([ref]$mn, [ref]$mx)
                    $w = [Math]::Abs($mx[0] - $mn[0])
                    $h = [Math]::Abs($mx[1] - $mn[1])
                    $x = $mn[0]
                    $y = $mn[1]
                    Write-Host "  Extents: X=$x Y=$y W=$w H=$h"

                    # Load to clipboard
                    $bmp = [System.Drawing.Bitmap]::FromFile($matchedImg.FullName)
                    [System.Windows.Forms.Clipboard]::SetImage($bmp)
                    Start-Sleep -Milliseconds 500

                    $cntBefore = $blk.Count
                    $xStr = $x.ToString('F4', [System.Globalization.CultureInfo]::InvariantCulture)
                    $yStr = $y.ToString('F4', [System.Globalization.CultureInfo]::InvariantCulture)
                    $coord = "$xStr,$yStr"
                    Write-Host "  Sending PASTECLIP at $coord"
                    $doc.SendCommand("_PASTECLIP`n$coord`n")
                    Start-Sleep -Seconds 4

                    $cntAfter = $blk.Count
                    Write-Host "  Count: $cntBefore -> $cntAfter"
                    $newOle = $null
                    if ($cntAfter -gt $cntBefore) {
                        for ($k = $cntAfter - 1; $k -ge $cntBefore; $k--) {
                            $cand = $blk.Item($k)
                            if ($cand.ObjectName -like '*Ole*') {
                                $newOle = $cand
                                Write-Host "  FOUND OLE: $($cand.ObjectName)"
                                break
                            }
                        }
                    }

                    if ($newOle) {
                        $newOle.LockAspectRatio = $false
                        $newOle.Width = $w
                        $newOle.Height = $h
                        $ins = [double[]]@($x, $y, 0.0)
                        $newOle.InsertionPoint = $ins
                        Write-Host "  OLE placed: Ins=($($newOle.InsertionPoint[0]),$($newOle.InsertionPoint[1])) W=$($newOle.Width) H=$($newOle.Height)"
                    } else {
                        Write-Host '  FAILED TO CREATE OLE!'
                        Write-Host "  CMDNAMES: $($doc.GetVariable('CMDNAMES'))"
                        Write-Host "  LASTPROMPT: $($doc.GetVariable('LASTPROMPT'))"
                    }
                    $bmp.Dispose()
                }
            }
        }
    } catch {
        Write-Host "Exception: $($_.Exception.Message)"
    }
}

$doc.Close($false)
$acad.Quit()
