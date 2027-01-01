param([string]$SevenZipPath)
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$directory = Join-Path $root 'build-assets\smartmontools-7.5'
New-Item -ItemType Directory -Force -Path $directory | Out-Null
if (-not $SevenZipPath) {
    $command = Get-Command 7z.exe -ErrorAction SilentlyContinue
    $SevenZipPath = if ($command) { $command.Source } else { Join-Path $env:ProgramFiles '7-Zip\7z.exe' }
}
if (-not (Test-Path -LiteralPath $SevenZipPath -PathType Leaf)) { throw '7-Zip is required to extract the pinned diagnostic tool (the vendor installer is never executed).' }

function Get-PinnedFile([string]$Name, [string]$Sha256) {
    $path = Join-Path $directory $Name
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        Invoke-WebRequest -Uri ('https://github.com/smartmontools/smartmontools/releases/download/RELEASE_7_5/' + $Name) -OutFile $path
    }
    if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $Sha256) { throw "Pinned smartmontools checksum failed: $Name" }
    return $path
}

$installer = Get-PinnedFile 'smartmontools-7.5.win32-setup.exe' '896337fcc253220614cf8cdbd5cf2321c5aa326a37a04160a672a281e6104c70'
$null = Get-PinnedFile 'smartmontools-7.5.tar.gz' '690b83ca331378da9ea0d9d61008c4b22dde391387b9bbad7f29387f2595f76e'
& $SevenZipPath x $installer "-o$directory" 'bin/smartctl.exe' 'doc/COPYING.txt' 'doc/AUTHORS.txt' -y | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Could not extract smartmontools.' }
$executable = Join-Path $directory 'bin\smartctl.exe'
if ((Get-FileHash -LiteralPath $executable -Algorithm SHA256).Hash -ne 'b5db94e5082c042be44994b7a4fa8f7b5c8e713b2ab1c9a560d8f7a7995ea27d') { throw 'Pinned smartctl checksum failed.' }
Write-Host 'SMART diagnostic tool and corresponding source verified.'
