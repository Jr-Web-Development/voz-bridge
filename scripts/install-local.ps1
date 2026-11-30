# Instala o VozBridge no perfil do usuário, sem instalador e sem admin.
#
# Uso (no Windows, de dentro da pasta do repositório ou de onde o dist foi copiado):
#   powershell -ExecutionPolicy Bypass -File scripts\install-local.ps1
#   powershell -ExecutionPolicy Bypass -File scripts\install-local.ps1 -SingleFile
#   powershell -ExecutionPolicy Bypass -File scripts\install-local.ps1 -StartWithWindows
#
# O que faz:
#   - copia dist\ (ou dist-single\ com -SingleFile) para %LOCALAPPDATA%\VozBridge\app
#   - cria atalho no menu Iniciar e (se pedido) na área de trabalho e na inicialização
#   - não escreve no registro, não pede elevação, não apaga nada fora da pasta do app
#
# Atenção: em Windows com Smart App Control ativo, binário não assinado é bloqueado
# (0x800711C7) mesmo instalado assim. Assine (scripts/sign.sh) ou publique na Store.

[CmdletBinding()]
param(
    [string]$Source,
    [switch]$SingleFile,
    [switch]$DesktopShortcut,
    [switch]$StartWithWindows
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
if (-not $Source) {
    $Source = if ($SingleFile) { Join-Path $repoRoot 'dist-single' } else { Join-Path $repoRoot 'dist' }
}

$exeName = 'VozBridge.exe'
$sourceExe = Join-Path $Source $exeName
if (-not (Test-Path $sourceExe)) {
    throw "Executável não encontrado: $sourceExe. Rode 'bash scripts/build.sh' (no WSL) ou copie dist\ para perto deste script."
}

$appDir = Join-Path $env:LOCALAPPDATA 'VozBridge\app'
Write-Host "Instalando em $appDir"

if (Test-Path $appDir) {
    # Mantém a pasta do app, mas nunca apaga configuração do usuário (%APPDATA%\VozBridge).
    Remove-Item $appDir -Recurse -Force
}
New-Item -ItemType Directory -Path $appDir -Force | Out-Null
Copy-Item (Join-Path $Source '*') -Destination $appDir -Recurse -Force

$exe = Join-Path $appDir $exeName
if (-not (Test-Path $exe)) {
    throw "Cópia incompleta: $exe ausente."
}

$signature = Get-AuthenticodeSignature $exe
Write-Host ("Assinatura: " + $signature.Status)
if ($signature.Status -ne 'Valid') {
    Write-Warning "Executável sem assinatura válida: em máquina com Smart App Control ativo ele será bloqueado (0x800711C7)."
}

$shell = New-Object -ComObject WScript.Shell

function New-Shortcut([string]$path) {
    $dir = Split-Path -Parent $path
    if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
    $link = $shell.CreateShortcut($path)
    $link.TargetPath = $exe
    $link.WorkingDirectory = $appDir
    $link.IconLocation = "$exe,0"
    $link.Description = 'VozBridge - ditado por voz'
    $link.Save()
    Write-Host "atalho: $path"
}

$startMenu = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\VozBridge.lnk'
New-Shortcut $startMenu

if ($DesktopShortcut) {
    New-Shortcut (Join-Path ([Environment]::GetFolderPath('Desktop')) 'VozBridge.lnk')
}

if ($StartWithWindows) {
    New-Shortcut (Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\Startup\VozBridge.lnk')
}

Write-Host ''
Write-Host 'Pronto. Para abrir: menu Iniciar -> VozBridge (ou o atalho da área de trabalho).'
Write-Host "Configuração: $env:APPDATA\VozBridge\settings.json"
Write-Host "Logs:         $env:LOCALAPPDATA\VozBridge\logs"
Write-Host 'Chave de API (exemplo): setx OPENROUTER_API_KEY "sua-chave"  -- depois reabra o app'
Write-Host ''
Write-Host 'Desinstalar: feche o app, apague a pasta do app e os atalhos:'
Write-Host "  Remove-Item '$appDir' -Recurse -Force"
Write-Host "  Remove-Item '$startMenu' -Force"
