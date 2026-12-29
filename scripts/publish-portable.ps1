param(
    [string]$Version = "1.0.0",
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [switch]$CreateZip
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$ProjectPath = Join-Path $RepoRoot "src\MangaReader.App\MangaReader.App.csproj"
$OutputDir = Join-Path $RepoRoot "dist\MangaReader-portable-$Runtime"

Write-Host "Publicando MangaReader v$Version ($Configuration, $Runtime, self-contained unpackaged)..." -ForegroundColor Cyan

if (Test-Path $OutputDir) {
    Remove-Item -Path $OutputDir -Recurse -Force
}

$Platform = if ($Runtime -eq "win-arm64") { "ARM64" } else { "x64" }

dotnet publish $ProjectPath `
    -c $Configuration `
    -r $Runtime `
    --self-contained true `
    -p:WindowsAppSDKSelfContained=true `
    -p:WindowsPackageType=None `
    -p:Platform=$Platform `
    -p:Version=$Version `
    -p:AssemblyVersion="$Version.0" `
    -p:FileVersion="$Version.0" `
    -o $OutputDir

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish falló con código de salida $LASTEXITCODE."
}

Write-Host "Publicación completada en: $OutputDir" -ForegroundColor Green

if ($CreateZip) {
    $ZipPath = "$OutputDir.zip"
    if (Test-Path $ZipPath) {
        Remove-Item -Path $ZipPath -Force
    }
    Compress-Archive -Path "$OutputDir\*" -DestinationPath $ZipPath
    Write-Host "Paquete ZIP generado en: $ZipPath" -ForegroundColor Green
}
