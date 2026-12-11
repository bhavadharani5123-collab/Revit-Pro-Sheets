Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

$testBmp = New-Object System.Drawing.Bitmap(100, 100)
$g = [System.Drawing.Graphics]::FromImage($testBmp)
$g.Clear([System.Drawing.Color]::Blue)
$g.Dispose()

[System.Windows.Forms.Clipboard]::SetImage($testBmp)

$acad = [Activator]::CreateInstance([Type]::GetTypeFromProgID('AutoCAD.Application'))
$acad.Visible = $false
$doc = $acad.Documents.Add()
Start-Sleep -Seconds 2

# Test 1: (command "_.PASTECLIP" '(0 0 0))
Write-Host "--- Test 1: (command _.PASTECLIP '(0 0 0)) ---"
$b1 = $doc.PaperSpace.Count
$doc.SendCommand('(command "_.PASTECLIP" ''(0 0 0))`n')
Start-Sleep -Seconds 3
$a1 = $doc.PaperSpace.Count
Write-Host "T1 Count: $b1 -> $a1"
if ($a1 -gt $b1) { Write-Host "T1 SUCCESS: $($doc.PaperSpace.Item($a1 - 1).ObjectName)" }

# Test 2: (vl-cmdf "_.PASTECLIP" '(0 0 0))
Write-Host "--- Test 2: (vl-cmdf _.PASTECLIP) ---"
$b2 = $doc.PaperSpace.Count
$doc.SendCommand('(vl-cmdf "_.PASTECLIP" ''(10 10 0))`n')
Start-Sleep -Seconds 3
$a2 = $doc.PaperSpace.Count
Write-Host "T2 Count: $b2 -> $a2"
if ($a2 -gt $b2) { Write-Host "T2 SUCCESS: $($doc.PaperSpace.Item($a2 - 1).ObjectName)" }

# Test 3: What does _PASTECLIP prompt for interactively?
Write-Host "--- Test 3: _PASTECLIP prompt inspection ---"
$doc.SendCommand("`003`003_PASTECLIP`n")
Start-Sleep -Seconds 2
Write-Host "CMD:" $doc.GetVariable("CMDNAMES")
Write-Host "PROMPT:" $doc.GetVariable("LASTPROMPT")
$doc.SendCommand("`003`003")

$doc.Close($false)
$acad.Quit()
$testBmp.Dispose()
