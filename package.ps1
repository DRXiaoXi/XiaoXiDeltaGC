param(
    [switch]$SkipMainBuild,
    [string]$OutputDirectory = '',
    [string]$Version = '4.0.0',
    [string]$SemVer = '4.0.0',
    [string]$GitHubRepo = 'DRXiaoXi/XiaoXiDeltaGC',
    [string]$ServerBaseUrl = 'https://deltaxiaoxi.xin/xiaoxideltagc',
    [string]$ReleaseNotes = ''
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$releaseDir = if ($OutputDirectory) { $OutputDirectory } else { Join-Path $root 'release' }
$version = $Version

# 1. Ensure fresh main exe (if currently running and already up-to-date, reuse without closing user window)
$mainExe = Join-Path $root 'XiaoXiDeltaGC.exe'
$isRunning = $null -ne (Get-Process -Name 'XiaoXiDeltaGC' -ErrorAction SilentlyContinue)
$newestSrc = (Get-ChildItem $root -Filter '*.cs' -File | Sort-Object LastWriteTime -Descending | Select-Object -First 1).LastWriteTime
if ($SkipMainBuild -or ($isRunning -and (Test-Path $mainExe) -and (Get-Item $mainExe).LastWriteTime -ge $newestSrc)) {
    Write-Host "Reusing up-to-date XiaoXiDeltaGC.exe (process currently open)." -ForegroundColor Yellow
} else {
    & (Join-Path $root 'build.ps1')
}

if (-not (Test-Path $releaseDir)) {
    New-Item -ItemType Directory -Path $releaseDir | Out-Null
}

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

# 2. Build embedded payload.zip for Setup.exe
$payloadZip = Join-Path $releaseDir '_payload_tmp.zip'
if (Test-Path $payloadZip) { Remove-Item $payloadZip -Force }

$payloadFiles = @('XiaoXiDeltaGC.exe', 'XiaoXiDeltaGC.wprp', 'README.md', 'AGENT_API.md', 'app.ico')
$zip = [System.IO.Compression.ZipFile]::Open($payloadZip, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($f in $payloadFiles) {
        $src = Join-Path $root $f
        if (-not (Test-Path $src)) { throw "Missing payload file: $src" }
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $src, $f, [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
} finally {
    $zip.Dispose()
}

# 3. Compile native dark-mode GUI Installer (Setup.exe)
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "csc.exe not found at $csc" }

$setupExe = Join-Path $releaseDir ("XiaoXiDeltaGC_v{0}_Setup.exe" -f $version)
$setupCs = Join-Path $root 'Installer\SetupProgram.cs'
$manifest = Join-Path $root 'app.manifest'
$icon = Join-Path $root 'app.ico'

$args = @(
    '/nologo',
    '/target:winexe',
    '/optimize+',
    '/platform:anycpu',
    '/codepage:65001',
    '/langversion:5',
    "/out:$setupExe",
    "/win32manifest:$manifest",
    "/win32icon:$icon",
    "/resource:$payloadZip,payload.zip",
    '/r:System.dll',
    '/r:System.Core.dll',
    '/r:System.Drawing.dll',
    '/r:System.Windows.Forms.dll',
    '/r:System.IO.Compression.dll',
    $setupCs
)

& $csc @args
if ($LASTEXITCODE -ne 0) {
    Remove-Item $payloadZip -Force -ErrorAction SilentlyContinue
    throw "Installer compilation failed with exit code $LASTEXITCODE"
}
Remove-Item $payloadZip -Force -ErrorAction SilentlyContinue

# 4. Build Portable Green ZIP
$portableZip = Join-Path $releaseDir ("XiaoXiDeltaGC_v{0}_Portable.zip" -f $version)
if (Test-Path $portableZip) { Remove-Item $portableZip -Force }

$pZip = [System.IO.Compression.ZipFile]::Open($portableZip, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    $folderPrefix = "XiaoXiDeltaGC_v$version/"
    foreach ($f in @('XiaoXiDeltaGC.exe', 'XiaoXiDeltaGC.wprp', 'README.md', 'AGENT_API.md')) {
        $src = Join-Path $root $f
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($pZip, $src, ($folderPrefix + $f), [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
} finally {
    $pZip.Dispose()
}

# 5. Copy standalone XiaoXiDeltaGC.exe & Generate SHA256SUMS.txt + update_manifest.json (UTF-8 without BOM)
$releaseExe = Join-Path $releaseDir 'XiaoXiDeltaGC.exe'
Copy-Item -Path $mainExe -Destination $releaseExe -Force

$shaMap = @{}
$sizeMap = @{}
$shaLines = @()
foreach ($art in @($releaseExe, $setupExe, $portableZip)) {
    $leaf = Split-Path -Leaf $art
    $h = (Get-FileHash -Path $art -Algorithm SHA256).Hash.ToLowerInvariant()
    $sz = (Get-Item $art).Length
    $shaMap[$leaf] = $h
    $sizeMap[$leaf] = $sz
    $shaLines += ("{0}  {1}  ({2:N0} bytes)" -f $h, $leaf, $sz)
}
$shaPath = Join-Path $releaseDir 'SHA256SUMS.txt'
[System.IO.File]::WriteAllText($shaPath, (($shaLines -join "`r`n") + "`r`n"), (New-Object System.Text.UTF8Encoding($false)))

$notesText = $ReleaseNotes
if ([string]::IsNullOrWhiteSpace($notesText)) {
    $notesFile = Join-Path $root 'release_notes.txt'
    if (Test-Path $notesFile) {
        $notesText = [System.IO.File]::ReadAllText($notesFile, [System.Text.Encoding]::UTF8).Trim()
    } else {
        $notesText = "XiaoXiDeltaGC v${SemVer}: Shader prewarm completeness check, graphics & texture streaming diagnostics, AI Agent hub, and auto-update support."
    }
}
$releaseUrl = if (-not [string]::IsNullOrWhiteSpace($GitHubRepo)) { "https://github.com/$GitHubRepo/releases/latest" } else { "" }
$manifestObj = [ordered]@{
    version     = $SemVer
    publishedAt = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
    exeFile     = 'XiaoXiDeltaGC.exe'
    exeSha256   = $shaMap['XiaoXiDeltaGC.exe']
    exeSize     = $sizeMap['XiaoXiDeltaGC.exe']
    zipFile     = (Split-Path -Leaf $portableZip)
    zipSha256   = $shaMap[(Split-Path -Leaf $portableZip)]
    zipSize     = $sizeMap[(Split-Path -Leaf $portableZip)]
    setupFile   = (Split-Path -Leaf $setupExe)
    setupSha256 = $shaMap[(Split-Path -Leaf $setupExe)]
    releaseUrl  = $releaseUrl
    notes       = $notesText
}
$manifestJson = $manifestObj | ConvertTo-Json -Depth 4
$manifestPath = Join-Path $releaseDir 'update_manifest.json'
[System.IO.File]::WriteAllText($manifestPath, ($manifestJson + "`r`n"), (New-Object System.Text.UTF8Encoding($false)))

$pkgBaseUrl = ($ServerBaseUrl.TrimEnd('/')) + "/packages/$SemVer"
$serverManifestObj = [ordered]@{
    version     = $SemVer
    publishedAt = $manifestObj.publishedAt
    exeFile     = 'XiaoXiDeltaGC.exe'
    exeUrl      = "$pkgBaseUrl/XiaoXiDeltaGC.exe"
    exeSha256   = $shaMap['XiaoXiDeltaGC.exe']
    exeSize     = $sizeMap['XiaoXiDeltaGC.exe']
    zipFile     = (Split-Path -Leaf $portableZip)
    zipUrl      = "$pkgBaseUrl/" + (Split-Path -Leaf $portableZip)
    zipSha256   = $shaMap[(Split-Path -Leaf $portableZip)]
    zipSize     = $sizeMap[(Split-Path -Leaf $portableZip)]
    setupFile   = (Split-Path -Leaf $setupExe)
    setupUrl    = "$pkgBaseUrl/" + (Split-Path -Leaf $setupExe)
    setupSha256 = $shaMap[(Split-Path -Leaf $setupExe)]
    releaseUrl  = $releaseUrl
    notes       = $notesText
}
$serverManifestPath = Join-Path $releaseDir 'update_manifest_server.json'
[System.IO.File]::WriteAllText($serverManifestPath, (($serverManifestObj | ConvertTo-Json -Depth 4) + "`r`n"), (New-Object System.Text.UTF8Encoding($false)))

Write-Host ""
Write-Host "=== Packaging Complete ===" -ForegroundColor Green
foreach ($l in $shaLines) { Write-Host $l -ForegroundColor Cyan }
Write-Host ("Manifest:       {0}" -f $manifestPath) -ForegroundColor Cyan
Write-Host ("ServerManifest: {0}" -f $serverManifestPath) -ForegroundColor Cyan
Write-Host ("Output dir:     {0}" -f $releaseDir) -ForegroundColor Green
