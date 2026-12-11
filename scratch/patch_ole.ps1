$file = 'C:\JSE_CSharp_Projects\Pro_Sheets\Pro_Sheets\Services\AutoCadOleBindingService.cs'
$src = [System.IO.File]::ReadAllText($file, [System.Text.Encoding]::UTF8)
Write-Host "File length: $($src.Length)"
Write-Host "Occurrences of TryGetEntityDwgExtents: $([regex]::Matches($src, 'TryGetEntityDwgExtents').Count)"
