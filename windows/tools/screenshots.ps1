# Tira as capturas de ecrã do README com dados sintéticos (tools/fake_xtream.py --showcase).
# Corre no Windows PowerShell 5.1 de um PC sem contas da app: apaga as pastas de dados da app.
# Uso: powershell -File windows/tools/screenshots.ps1 -App <Offside.exe> -Out <pasta> [-LiveFile <ts>]
param(
    [Parameter(Mandatory)] [string] $App,
    [Parameter(Mandatory)] [string] $Out,
    [string] $LiveFile
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing, System.Windows.Forms, System.Security, UIAutomationClient, UIAutomationTypes, Microsoft.VisualBasic

$repo = Resolve-Path "$PSScriptRoot/../.."
New-Item -ItemType Directory -Force $Out | Out-Null
$roaming = Join-Path $env:APPDATA 'Offside IPTV'
$local = Join-Path $env:LOCALAPPDATA 'Offside IPTV'
Remove-Item -Recurse -Force $roaming, $local -ErrorAction SilentlyContinue

Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class ScreenCopy {
    [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] public static extern bool BitBlt(IntPtr dest, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, int operation);
}
'@

function Save-Screen([string] $name) {
    # O rato num canto: por cima de um item, ele fica destacado como se tivesse o foco.
    [System.Windows.Forms.Cursor]::Position = New-Object System.Drawing.Point 1919, 1079
    Start-Sleep -Milliseconds 500
    $bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bitmap = New-Object System.Drawing.Bitmap $bounds.Width, $bounds.Height
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    # CAPTUREBLT também apanha as janelas transparentes, como a dos controlos do player.
    $target = $graphics.GetHdc()
    $screen = [ScreenCopy]::GetDC([IntPtr]::Zero)
    [ScreenCopy]::BitBlt($target, 0, 0, $bounds.Width, $bounds.Height, $screen, $bounds.X, $bounds.Y, 0x40CC0020) | Out-Null
    [ScreenCopy]::ReleaseDC([IntPtr]::Zero, $screen) | Out-Null
    $graphics.ReleaseHdc($target)
    $bitmap.Save((Join-Path $Out "$name.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $graphics.Dispose(); $bitmap.Dispose()
    Write-Host "saved $name ($($bounds.Width)x$($bounds.Height))"
}

# Guarda o processo em $script:proc: o que uma função do PowerShell escreve também vai no "return".
function Start-App {
    $process = Start-Process -FilePath $App -PassThru
    for ($i = 0; $i -lt 60 -and $process.MainWindowHandle -eq 0; $i++) { Start-Sleep -Milliseconds 500; $process.Refresh() }
    if ($process.MainWindowHandle -eq 0) { throw 'the app window did not open' }
    Start-Sleep -Seconds 3
    Send-Keys $process '{F11}'
    Start-Sleep -Seconds 2
    $script:proc = $process
}

function Stop-App($process) {
    $process.CloseMainWindow() | Out-Null
    if (-not $process.WaitForExit(10000)) { $process.Kill() }
}

function Send-Keys($process, [string] $keys) {
    try { [Microsoft.VisualBasic.Interaction]::AppActivate($process.Id) } catch { Write-Host "activate: $_" }
    Start-Sleep -Milliseconds 300
    [System.Windows.Forms.SendKeys]::SendWait($keys)
}

function Find-All($process, $controlType) {
    $process.Refresh()
    $root = [System.Windows.Automation.AutomationElement]::FromHandle([IntPtr]$process.MainWindowHandle)
    $condition = New-Object System.Windows.Automation.PropertyCondition ([System.Windows.Automation.AutomationElement]::ControlTypeProperty), $controlType
    return $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $condition)
}

function Invoke-Button($process, [string] $name) {
    foreach ($button in (Find-All $process ([System.Windows.Automation.ControlType]::Button))) {
        if ($button.Current.Name -eq $name) {
            $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
            return
        }
    }
    throw "button not found: $name"
}

# Servidor com dados inventados: nenhum canal, clube ou filme é real.
$serverArgs = @("$repo/tools/fake_xtream.py", '--showcase', '--posters', '--channels', '600', '--movies', '1500', '--series', '300')
if ($LiveFile) { $serverArgs += @('--live-file', $LiveFile, '--live-seconds', '20', '--live-gap-at', '1000000') }
$server = Start-Process -FilePath python -ArgumentList $serverArgs -PassThru -WindowStyle Hidden
Start-Sleep -Seconds 2

try {
    # 1. Entrar, com o formulário preenchido com valores de exemplo.
    Start-App
    $edits = Find-All $proc ([System.Windows.Automation.ControlType]::Edit)
    $values = @('My provider', 'http://provider.example:8080', 'demo')
    for ($i = 0; $i -lt [Math]::Min($edits.Count, $values.Count); $i++) {
        $edits[$i].GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($values[$i])
    }
    Start-Sleep -Seconds 1
    Save-Screen 'windows-sign-in'
    Stop-App $proc

    # 2. Uma conta já guardada, ligada ao servidor sintético e ao guia dele.
    $accounts = '{"accounts":[{"id":"demo","name":"Demo","server":"http://127.0.0.1:8099","username":"test","password":"test","epgUrl":"http://127.0.0.1:8099/epg.xml"}],"activeId":"demo"}'
    $entropy = [System.Text.Encoding]::UTF8.GetBytes('offside-iptv-accounts-v1')
    $sealed = [System.Security.Cryptography.ProtectedData]::Protect([System.Text.Encoding]::UTF8.GetBytes($accounts), $entropy, 'CurrentUser')
    New-Item -ItemType Directory -Force $roaming | Out-Null
    [System.IO.File]::WriteAllBytes((Join-Path $roaming 'accounts.dat'), $sealed)

    Start-App
    Start-Sleep -Seconds 40
    # Da primeira vez, o foco fica no cabeçalho até haver jogos: passa para o primeiro.
    Send-Keys $proc '{DOWN}'
    Start-Sleep -Seconds 1
    Save-Screen 'windows-start'

    if ($LiveFile) {
        # O jogo com o foco. A faixa do canal some ao fim de 3 s: I mostra-a de novo, com as estatísticas.
        Send-Keys $proc '{ENTER}'
        Start-Sleep -Seconds 6
        Send-Keys $proc 'i'
        Start-Sleep -Seconds 1
        Save-Screen 'windows-player'
        Send-Keys $proc '{ESC}'
        Start-Sleep -Seconds 2
    }

    Invoke-Button $proc 'CHANNELS'; Start-Sleep -Seconds 4
    Save-Screen 'windows-channels'
    Invoke-Button $proc 'MOVIES'; Start-Sleep -Seconds 12
    Save-Screen 'windows-movies'
    Invoke-Button $proc 'SERIES'; Start-Sleep -Seconds 12
    Save-Screen 'windows-series'
    Invoke-Button $proc 'SETTINGS'; Start-Sleep -Seconds 3
    Save-Screen 'windows-settings'

    Stop-App $proc
}
catch {
    Save-Screen 'error'
    throw
}
finally {
    Stop-Process -Id $server.Id -Force -ErrorAction SilentlyContinue
}

# A imagem de partilha do repositório (1280x640): o nome, o que a app faz e parte do ecrã dos canais.
# O ficheiro tem BOM para o PowerShell 5.1 o ler como UTF-8; o ponto do meio vai por código na mesma.
$fonts = New-Object System.Drawing.Text.PrivateFontCollection
$fonts.AddFontFile("$repo/app/src/main/res/font/barlow_semicondensed_extrabold.ttf")
$fonts.AddFontFile("$repo/app/src/main/res/font/barlow_semicondensed_semibold.ttf")
$heavy = $fonts.Families | Where-Object { $_.Name -like '*ExtraBold*' } | Select-Object -First 1
$medium = $fonts.Families | Where-Object { $_.Name -like '*SemiBold*' } | Select-Object -First 1
if (-not $heavy) { $heavy = $fonts.Families[0] }
if (-not $medium) { $medium = $fonts.Families[-1] }
function New-Font($family, [float] $size) {
    return New-Object System.Drawing.Font $family, $size, ([System.Drawing.FontStyle]::Regular), ([System.Drawing.GraphicsUnit]::Pixel)
}
function New-Brush([int] $r, [int] $g, [int] $b) {
    return New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb($r, $g, $b))
}

$preview = New-Object System.Drawing.Bitmap 1280, 640
$g = [System.Drawing.Graphics]::FromImage($preview)
$g.SmoothingMode = 'AntiAlias'; $g.InterpolationMode = 'HighQualityBicubic'; $g.TextRenderingHint = 'AntiAliasGridFit'
$g.Clear([System.Drawing.Color]::FromArgb(11, 18, 32))

# O canto de cima à esquerda do ecrã dos canais, a dois terços do tamanho: lê-se, e sai pela direita.
$shot = [System.Drawing.Image]::FromFile((Join-Path $Out 'windows-channels.png'))
$source = New-Object System.Drawing.Rectangle 0, 0, 1080, 720
$target = New-Object System.Drawing.Rectangle 560, 80, 810, 540
$g.DrawImage($shot, $target, $source, [System.Drawing.GraphicsUnit]::Pixel)
$shot.Dispose()
$g.DrawRectangle((New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(40, 52, 75)), 2), $target)

$wordmark = New-Font $heavy 68
$size = $g.MeasureString('OFFSIDE', $wordmark)
$g.FillRectangle((New-Brush 244 246 250), 64, 150, [int]$size.Width + 44, 100)
$g.DrawString('OFFSIDE', $wordmark, (New-Brush 11 18 32), 86, (200 - $size.Height / 2))
$g.DrawString("IPTV player for live sport,`nas close to live as`nthe stream allows", (New-Font $medium 38), (New-Brush 244 246 250), 60, 282)
$dot = [char]0x00B7
$g.DrawString("ANDROID TV  $dot  FIRE TV  $dot  WINDOWS", (New-Font $heavy 22), (New-Brush 29 227 143), 64, 452)
$g.DrawString('Free and open source', (New-Font $medium 22), (New-Brush 160 170 190), 64, 488)
$g.Dispose()
$preview.Save((Join-Path $Out 'social-preview.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$preview.Dispose()
Write-Host 'saved social-preview'
