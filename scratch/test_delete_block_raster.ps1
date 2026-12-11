$exportDir = "C:\Users\jse2513\AppData\Local\Temp\42e65959-55e0-483f-9673-c668dac539a5\ProSheets\Jobs\Job_C5132-SDW-2WR5454-WP_7ec0ac561e15408f8ec0b9806afff411\Export"
$exportDwg = Join-Path $exportDir "C5132-SDW-2WR5454-WP-2GF3078 - WATER SUPPLY LAYOUT - GROUND LEVEL BUILDINGS - AW 38.dwg"
$testDwg = "C:\JSE_CSharp_Projects\Pro_Sheets\scratch\test_delete_block_raster.dwg"
Copy-Item $exportDwg $testDwg -Force

$acad = [Activator]::CreateInstance([Type]::GetTypeFromProgID('AutoCAD.Application'))
$acad.Visible = $false
Start-Sleep -Seconds 2

$doc = $acad.Documents.Open($testDwg, $false)
Start-Sleep -Seconds 3

# Find block definition containing Client raster
$rasterHandle = $null
$blockName = $null
for ($i = 0; $i -lt $doc.Blocks.Count; $i++) {
    $blk = $doc.Blocks.Item($i)
    for ($j = 0; $j -lt $blk.Count; $j++) {
        try {
            $ent = $blk.Item($j)
            if ($ent.ObjectName -eq "AcDbRasterImage") {
                Write-Host "Found raster in block '$($blk.Name)': Handle=$($ent.Handle) Name=$($ent.Name)"
                $rasterHandle = $ent.Handle
                $blockName = $blk.Name
                break
            }
        } catch {}
    }
    if ($rasterHandle) { break }
}

if ($rasterHandle) {
    Write-Host "Attempting delete via LISP: handle $rasterHandle"
    $lisp = "(progn (vl-load-com) (setq _rent (handent `"$rasterHandle`")) (if _rent (vla-delete (vlax-ename->vla-object _rent))))`n"
    $doc.SendCommand($lisp)
    Start-Sleep -Seconds 2

    # Verify if entity still exists
    $checkLisp = "(progn (setq _chk (handent `"$rasterHandle`")) (if _chk (princ `"\nSTILL_EXISTS`") (princ `"\nDELETED_SUCCESS`")))`n"
    $doc.SendCommand($checkLisp)
    Start-Sleep -Seconds 1
    Write-Host "Last prompt: $($doc.GetVariable('LASTPROMPT'))"

    # Also check via COM
    $bDef = $doc.Blocks.Item($blockName)
    $stillThere = $false
    for ($j = 0; $j -lt $bDef.Count; $j++) {
        try {
            $ent = $bDef.Item($j)
            if ($ent.Handle -eq $rasterHandle) {
                $stillThere = $true
                break
            }
        } catch {}
    }
    Write-Host "Entity still in block def: $stillThere"
}

$doc.Close($false)
$acad.Quit()
