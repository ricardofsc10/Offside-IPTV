# Descarrega o libmpv-2.dll (compilação do mpv para Windows de shinchiro) para windows/mpv.
# Uso: pwsh windows/tools/get-mpv.ps1
# O ficheiro fica fora do Git. A CI faz o mesmo antes de compilar.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$target = Join-Path $root 'mpv'
New-Item -ItemType Directory -Force -Path $target | Out-Null

$headers = @{ 'User-Agent' = 'offside-build' }
if ($env:GITHUB_TOKEN) { $headers['Authorization'] = "Bearer $env:GITHUB_TOKEN" }
$release = Invoke-RestMethod -Headers $headers -Uri 'https://api.github.com/repos/shinchiro/mpv-winbuild-cmake/releases/latest'
# A versão x86_64 genérica funciona em qualquer PC de 64 bits. A "v3" exige AVX2.
$asset = $release.assets | Where-Object { $_.name -match '^mpv-dev-x86_64-\d{8}-git-[0-9a-f]+\.7z$' } | Select-Object -First 1
if (-not $asset) { throw 'mpv-dev-x86_64 not found in the latest release' }

$archive = Join-Path ([IO.Path]::GetTempPath()) $asset.name
Invoke-WebRequest -Headers $headers -Uri $asset.browser_download_url -OutFile $archive
$extract = Join-Path ([IO.Path]::GetTempPath()) 'mpv-dev'
if (Test-Path $extract) { Remove-Item -Recurse -Force $extract }
& 7z x $archive "-o$extract" -y | Out-Null
Copy-Item (Join-Path $extract 'libmpv-2.dll') $target -Force
Set-Content -Path (Join-Path $target 'VERSION.txt') -Value $asset.name
Write-Host "libmpv-2.dll from $($asset.name)"
