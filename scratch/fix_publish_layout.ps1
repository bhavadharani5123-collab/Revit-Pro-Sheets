$ProjectDir = 'C:\JSE_CSharp_Projects\Pro_Sheets\Pro_Sheets'

$Entries = @(
    @{ Tag='R24'; Year='2024' },
    @{ Tag='R25'; Year='2025' },
    @{ Tag='R26'; Year='2026' },
    @{ Tag='R27'; Year='2027' }
)

foreach ($entry in $Entries) {
    $tag  = $entry.Tag
    $year = $entry.Year
    $base = Join-Path $ProjectDir "bin\Release $tag\publish\Revit $year Release $tag addin"
    $sub  = Join-Path $base 'Pro_Sheets'

    if (-not (Test-Path $base)) {
        Write-Host "SKIP Revit $year - publish dir not found: $base"
        continue
    }

    if (-not (Test-Path $sub)) {
        New-Item -ItemType Directory $sub -Force | Out-Null
    }

    Get-ChildItem $base -File | Where-Object { $_.Name -ne 'Pro_Sheets.addin' } | Move-Item -Destination $sub -Force -ErrorAction SilentlyContinue

    $addinDst = Join-Path $base 'Pro_Sheets.addin'
    if (-not (Test-Path $addinDst)) {
        $addinSrc = Join-Path $ProjectDir 'Pro_Sheets.addin'
        if (Test-Path $addinSrc) { Copy-Item $addinSrc $addinDst -Force }
    }

    $dll   = Join-Path $sub 'Pro_Sheets.dll'
    $addin = Join-Path $base 'Pro_Sheets.addin'
    if ((Test-Path $dll) -and (Test-Path $addin)) {
        Write-Host "OK  Revit $year -> addin + DLL found"
    } else {
        Write-Host "FAIL Revit $year"
        if (-not (Test-Path $addin)) { Write-Host "  Missing: Pro_Sheets.addin" }
        if (-not (Test-Path $dll))   { Write-Host "  Missing: Pro_Sheets\Pro_Sheets.dll" }
    }
}
