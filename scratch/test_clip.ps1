Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$testBmp = New-Object System.Drawing.Bitmap(100, 100)
$g = [System.Drawing.Graphics]::FromImage($testBmp)
$g.Clear([System.Drawing.Color]::Green)
$g.Dispose()

[System.Windows.Forms.Clipboard]::SetImage($testBmp)

$acad = [Activator]::CreateInstance([Type]::GetTypeFromProgID('AutoCAD.Application'))
$acad.Visible = $true
$acad.WindowState = 1
Start-Sleep -Seconds 2
$doc = $acad.Documents.Add()
Start-Sleep -Seconds 2

$before = $doc.PaperSpace.Count
$doc.SendCommand("_PASTECLIP`n0,0`n")
Start-Sleep -Seconds 4

$after = $doc.PaperSpace.Count
Write-Host "Before: $before After: $after"

if ($after -gt $before) {
    $ent = $doc.PaperSpace.Item($after - 1)
    Write-Host "SUCCESS! Created ObjectName: $($ent.ObjectName)"
} else {
    Write-Host "FAILED to paste OLE!"
    Write-Host "CMDNAMES: $($doc.GetVariable('CMDNAMES'))"
    Write-Host "LASTPROMPT: $($doc.GetVariable('LASTPROMPT'))"
}

$doc.Close($false)
$acad.Quit()
$testBmp.Dispose()
