param(
    [string]$Version = "1.0.5",
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [switch]$PublishRelease,
    [string]$ReleaseNotes = ""
)

$ErrorActionPreference = "Stop"
$RepoRoot = Split-Path -Parent $PSScriptRoot
$PublishScript = Join-Path $PSScriptRoot "publish-portable.ps1"
$IssPath = Join-Path $RepoRoot "installer\MangaReader.iss"

Write-Host "=== 1/2 Publicando MangaReader v$Version ($Runtime) ===" -ForegroundColor Cyan
& $PublishScript -Version $Version -Configuration $Configuration -Runtime $Runtime

Write-Host "=== 2/2 Compilando instalador Setup con Inno Setup 6 ===" -ForegroundColor Cyan
$IsccCandidates = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
)

$Iscc = $IsccCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $Iscc) {
    $cmd = Get-Command iscc -ErrorAction SilentlyContinue
    if ($cmd) { $Iscc = $cmd.Source }
}

if (-not $Iscc) {
    throw "No se encontró Inno Setup 6 (ISCC.exe). Instalalo con: winget install JRSoftware.InnoSetup"
}

& $Iscc "/DMyAppVersion=$Version" $IssPath
if ($LASTEXITCODE -ne 0) {
    throw "ISCC.exe falló con código de salida $LASTEXITCODE."
}

$OutputFile = Join-Path $RepoRoot "dist\installer\MangaReader-Setup-$Version-$Runtime.exe"
Write-Host "Instalador generado en: $OutputFile" -ForegroundColor Green

if ($PublishRelease) {
    $gh = Get-Command gh -ErrorAction SilentlyContinue
    if (-not $gh) {
        throw "No se encontró GitHub CLI (gh). Instalalo con: winget install --id GitHub.cli y luego ejecutá: gh auth login"
    }

    $Tag = "v$Version"
    $NotesText = if ([string]::IsNullOrWhiteSpace($ReleaseNotes)) { "MangaReader $Tag" } else { $ReleaseNotes }

    Write-Host "=== Subiendo $Tag a GitHub Releases ===" -ForegroundColor Cyan
    $prevErrorAction = $ErrorActionPreference
    $ErrorActionPreference = "Continue"
    & gh release view $Tag 1>$null 2>$null
    $releaseExists = ($LASTEXITCODE -eq 0)
    $ErrorActionPreference = $prevErrorAction

    if ($releaseExists) {
        & gh release upload $Tag $OutputFile --clobber
        if (-not [string]::IsNullOrWhiteSpace($ReleaseNotes)) {
            & gh release edit $Tag --title "MangaReader $Tag" --notes $NotesText
        }
    } else {
        & gh release create $Tag $OutputFile --title "MangaReader $Tag" --notes $NotesText
    }
    if ($LASTEXITCODE -ne 0) {
        throw "Falló la publicación en GitHub Releases ($Tag)."
    }
    Write-Host "Release $Tag publicada en GitHub." -ForegroundColor Green
} else {
    Write-Host "Subí este .exe a una Release en GitHub con el tag v$Version para que el actualizador automático lo detecte." -ForegroundColor Yellow
}
