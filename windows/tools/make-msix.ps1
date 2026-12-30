<#
.SYNOPSIS
  Monta o pacote MSIX da Microsoft Store a partir da app já publicada (dotnet publish).

.DESCRIPTION
  Copia a app para uma pasta de pacote, junta o manifesto e os logótipos de windows/package, gera o
  resources.pri (para o Windows escolher o logótipo do tamanho certo) e cria o .msix com o makeappx
  do Windows SDK. O pacote não é assinado: a Store assina-o ao publicar.

  A pasta do pacote fica em -Out\layout. Com o Modo de programador ligado, instala-se sem assinatura:
    Add-AppxPackage -Register <pasta>\AppxManifest.xml

.EXAMPLE
  ./windows/tools/make-msix.ps1 -App windows/artifacts/Offside -Version 0.2.0 -Out windows/artifacts/store `
    -IdentityName 12345Name.OffsideIPTV -Publisher "CN=..." -PublisherDisplayName "Offside IPTV"
#>
param(
  [Parameter(Mandatory)] [string] $App,
  [Parameter(Mandatory)] [string] $Version,
  [Parameter(Mandatory)] [string] $Out,
  [Parameter(Mandatory)] [string] $IdentityName,
  [Parameter(Mandatory)] [string] $Publisher,
  [Parameter(Mandatory)] [string] $PublisherDisplayName
)

$ErrorActionPreference = 'Stop'
$package = Join-Path $PSScriptRoot '..\package'

# A Store só aceita versões a.b.c.0: o quarto número é dela.
if ($Version -notmatch '^(\d+)\.(\d+)\.(\d+)$') { throw "version must be a.b.c, got '$Version'" }
$msixVersion = "$Version.0"

function Find-SdkTool([string] $name) {
  $root = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
  $tool = Get-ChildItem $root -Recurse -Filter $name -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -match '\\x64\\' } |
    Sort-Object { [version]($_.FullName -replace '.*\\bin\\([\d.]+)\\.*', '$1') } -Descending |
    Select-Object -First 1
  if (-not $tool) { throw "$name not found: install the Windows 10/11 SDK" }
  $tool.FullName
}
$makeappx = Find-SdkTool 'makeappx.exe'
$makepri = Find-SdkTool 'makepri.exe'

$layout = Join-Path $Out 'layout'
if (Test-Path $layout) { Remove-Item $layout -Recurse -Force }
New-Item -ItemType Directory -Force -Path $layout | Out-Null
Copy-Item (Join-Path $App '*') $layout -Recurse
Copy-Item (Join-Path $package 'Assets') $layout -Recurse

$manifest = Get-Content (Join-Path $package 'AppxManifest.xml') -Raw
$values = @{
  IdentityName = $IdentityName
  Publisher = $Publisher
  PublisherDisplayName = $PublisherDisplayName
  Version = $msixVersion
}
foreach ($key in $values.Keys) {
  $manifest = $manifest.Replace("`$$key`$", [System.Security.SecurityElement]::Escape($values[$key]))
}
if ($manifest -match '\$[A-Za-z]+\$') { throw "manifest still has a placeholder: $($Matches[0])" }
Set-Content (Join-Path $layout 'AppxManifest.xml') $manifest -Encoding UTF8

# O resources.pri diz ao Windows que Square44x44Logo.png tem versões scale-200, targetsize-24, etc.
# Só indexa os logótipos: numa pasta à parte, com os mesmos caminhos do pacote, para os ficheiros
# da app não entrarem no índice.
$priRoot = Join-Path $Out 'pri'
if (Test-Path $priRoot) { Remove-Item $priRoot -Recurse -Force }
New-Item -ItemType Directory -Force -Path $priRoot | Out-Null
Copy-Item (Join-Path $package 'Assets') $priRoot -Recurse
$config = Join-Path $Out 'priconfig.xml'
& $makepri createconfig /cf $config /dq en-US /pv 10.0.0 /o | Out-Host
if ($LASTEXITCODE) { throw "makepri createconfig failed ($LASTEXITCODE)" }
& $makepri new /pr $priRoot /cf $config /mn (Join-Path $layout 'AppxManifest.xml') /of (Join-Path $layout 'resources.pri') /o | Out-Host
if ($LASTEXITCODE) { throw "makepri new failed ($LASTEXITCODE)" }

$msix = Join-Path $Out "Offside-IPTV-$Version.msix"
& $makeappx pack /d $layout /p $msix /o | Out-Host
if ($LASTEXITCODE) { throw "makeappx pack failed ($LASTEXITCODE)" }
Write-Host "package: $msix"
