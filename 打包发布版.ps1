param(
    [ValidateSet("Universal", "Dedicated", "All")]
    [string]$Edition = "Universal",
    [string]$Version = "v6.0",
    [bool]$IncludePawnIoInstaller = $true
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Add-Type -AssemblyName System.IO.Compression.FileSystem

function New-CleanEditionZip([string]$srcDistDir, [string]$outZipPath, [bool]$includePawnIo) {
    if (-not (Test-Path (Join-Path $srcDistDir "RigKeeper.exe"))) {
        throw "Build output not found: $(Join-Path $srcDistDir 'RigKeeper.exe'). Please run 编译RigKeeper.cmd first."
    }

    $stage = Join-Path $env:TEMP ("RigKeeper_Pkg_" + [Guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path (Join-Path $stage "logs") -Force | Out-Null
    New-Item -ItemType Directory -Path (Join-Path $stage "dist") -Force | Out-Null

    foreach ($doc in @("README.md", "LICENSE", "THIRD_PARTY_NOTICES.md", "安装PawnIO硬件直读驱动.cmd", "开启管理员免弹窗自启.cmd", "免弹窗启动RigKeeper.vbs")) {
        $docPath = Join-Path $root $doc
        if (Test-Path $docPath) {
            Copy-Item $docPath $stage -Force
        }
    }

    $pioSrc = Join-Path $root "tools\PawnIO_setup.exe"
    if (-not (Test-Path $pioSrc)) { $pioSrc = Join-Path $root "PawnIO_setup.exe" }
    if ($includePawnIo -and (Test-Path $pioSrc)) {
        Copy-Item $pioSrc (Join-Path $stage "dist\PawnIO_setup.exe") -Force
    }

    Copy-Item (Join-Path $srcDistDir "RigKeeper.exe") (Join-Path $stage "dist\RigKeeper.exe") -Force
    Copy-Item (Join-Path $srcDistDir "*.bin") (Join-Path $stage "dist") -Force

    if (Test-Path $outZipPath) { Remove-Item $outZipPath -Force }
    [System.IO.Compression.ZipFile]::CreateFromDirectory($stage, $outZipPath, [System.IO.Compression.CompressionLevel]::Optimal, $false)
    Remove-Item $stage -Recurse -Force
    Write-Host ("[Packaged] " + $outZipPath + " (" + (Get-Item $outZipPath).Length + " bytes)")
}

if ($Edition -eq "Universal" -or $Edition -eq "All") {
    New-CleanEditionZip (Join-Path $root "dist") (Join-Path $root ("RigKeeper_Universal_" + $Version + ".zip")) $IncludePawnIoInstaller
}

if ($Edition -eq "Dedicated" -or $Edition -eq "All") {
    New-CleanEditionZip (Join-Path $root "dist_dedicated") (Join-Path $root ("RigKeeper_Dedicated_" + $Version + ".zip")) $IncludePawnIoInstaller
}
