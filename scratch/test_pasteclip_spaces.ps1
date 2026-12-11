Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

# Create a test image
$testBmp = New-Object System.Drawing.Bitmap(200, 100)
$g = [System.Drawing.Graphics]::FromImage($testBmp)
$g.Clear([System.Drawing.Color]::Red)
$g.Dispose()
[System.Windows.Forms.Clipboard]::SetImage($testBmp)

$acad = [Activator]::CreateInstance([Type]::GetTypeFromProgID('AutoCAD.Application'))
$acad.Visible = $true
$acad.WindowState = 1
Start-Sleep -Seconds 2

$doc = $acad.Documents.Add()
Start-Sleep -Seconds 2

# Baseline counts
Write-Host "=== BASELINE ==="
Write-Host "ModelSpace: $($doc.ModelSpace.Count)"
Write-Host "PaperSpace: $($doc.PaperSpace.Count)"
Write-Host "ActiveSpace: $($doc.GetVariable('TILEMODE'))"   # 0=paper, 1=model

# Switch to PaperSpace first (TILEMODE = 0)
$doc.SendCommand("_TILEMODE 0`n")
Start-Sleep -Seconds 2
Write-Host "After TILEMODE 0 - ActiveSpace TILEMODE: $($doc.GetVariable('TILEMODE'))"

# PSPACE command to ensure we are in paper space, not floating viewport model space
$doc.SendCommand("_PSPACE`n")
Start-Sleep -Seconds 1
Write-Host "After PSPACE - CVPORT: $($doc.GetVariable('CVPORT'))"

# Now paste at origin
$msB = $doc.ModelSpace.Count
$psB = $doc.PaperSpace.Count
Write-Host "`n=== BEFORE PASTE: MS=$msB PS=$psB ==="

$doc.SendCommand("_PASTECLIP`n0,0`n")
Start-Sleep -Seconds 4

$msA = $doc.ModelSpace.Count
$psA = $doc.PaperSpace.Count
Write-Host "=== AFTER PASTE: MS=$msA PS=$psA ==="

if ($msA -gt $msB) {
    $ent = $doc.ModelSpace.Item($msA - 1)
    Write-Host "Entity in MODELSPACE: $($ent.ObjectName)"
}
if ($psA -gt $psB) {
    $ent = $doc.PaperSpace.Item($psA - 1)
    Write-Host "Entity in PAPERSPACE: $($ent.ObjectName)"
    # Check it can be moved
    Write-Host "Width: $($ent.Width)"
    Write-Host "Height: $($ent.Height)"
}

# Check all layouts
Write-Host "`n=== LAYOUTS ==="
$layouts = $doc.Layouts
for ($i = 0; $i -lt $layouts.Count; $i++) {
    $lay = $layouts.Item($i)
    $blk = $lay.Block
    Write-Host "Layout '$($lay.Name)': Block.Count = $($blk.Count)"
    for ($e = 0; $e -lt $blk.Count; $e++) {
        try { Write-Host "  [$e] $($blk.Item($e).ObjectName)" } catch {}
    }
}

$doc.Close($false)
$acad.Quit()
$testBmp.Dispose()
