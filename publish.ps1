# publish.ps1
# Runs the tests, then publishes:
#   publish\InventoryApi.exe   the API (self-contained single file)
#   publish\AmeSync\           the desktop sync app (self-contained folder)
#
# Run this BEFORE building the Inno Setup installer.
# Usage (from backend-api-csharp\ folder):
#   .\publish.ps1

Set-Location $PSScriptRoot

$project    = Join-Path $PSScriptRoot "InventoryApi"
$outputPath = Join-Path $PSScriptRoot "publish"

# dotnet is not always on PATH
$dotnet = "$env:ProgramFiles\dotnet\dotnet.exe"
if (-not (Test-Path $dotnet)) { $dotnet = "dotnet" }

function Assert-Success([string]$what) {
    if ($LASTEXITCODE -ne 0) {
        Write-Host ""
        Write-Host "  $what FAILED." -ForegroundColor Red
        exit 1
    }
}

Write-Host ""
Write-Host "  AME Inventory - Publishing self-contained release..." -ForegroundColor Cyan
Write-Host ""

& $dotnet test (Join-Path $PSScriptRoot "AmeSync.Tests") -v q
Assert-Success "Tests"

& $dotnet publish "$project" `
    -c Release `
    -r win-x86 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:SyncBuild=false `
    -o "$outputPath"

Assert-Success "API publish"

$syncPath = Join-Path $outputPath "AmeSync"
& $dotnet publish (Join-Path $PSScriptRoot "AmeSync.App") -c Release -r win-x86 --self-contained true -p:PublishReadyToRun=true -o "$syncPath"
Assert-Success "Sync app publish"

# Clear NXCOMPAT (0x100 in DllCharacteristics) on the app exe. With it set, a 32-bit process has DEP
# permanently on, and the old QBXMLRP2.dll of QuickBooks 2012 crashes it during the permission prompt.
$appExe = Join-Path $syncPath "AmeSync.exe"
$bytes = [IO.File]::ReadAllBytes($appExe)
$at = [BitConverter]::ToInt32($bytes, 0x3C) + 24 + 70
$flags = [BitConverter]::ToUInt16($bytes, $at) -band 0xFEFF
[BitConverter]::GetBytes([uint16]$flags).CopyTo($bytes, $at)
[IO.File]::WriteAllBytes($appExe, $bytes)

Write-Host ""
Write-Host "  Published successfully to: $outputPath" -ForegroundColor Green
Write-Host ""
Write-Host "  Files ready for installer:" -ForegroundColor Yellow
Get-ChildItem $outputPath | Format-Table Name, @{N="Size";E={"{0:N0} KB" -f ($_.Length/1KB)}} -AutoSize
Write-Host ""
Write-Host "  Next step: open installer.iss in Inno Setup and click Build > Compile." -ForegroundColor Cyan
