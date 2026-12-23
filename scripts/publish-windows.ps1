<#
.SYNOPSIS
  Publishes the Windows desktop app and the Windows CLI as ZIP files.
.DESCRIPTION
  Produces, below -OutDir:
    ble-sniffer-studio-app-win-x64.zip              WPF app, self-contained (no .NET install needed)
    ble-sniffer-studio-app-win-x64-fdd.zip          WPF app, framework dependent (needs the .NET 10 Desktop Runtime)
    ble-sniffer-studio-cli-win-x64.zip              command line program, self-contained
  The WebView2 runtime is required on the PC (part of Windows 11 and of current Windows 10 updates).
  Also works with PowerShell on Linux / macOS (cross publish).
#>
param(
    [string]$OutDir = "artifacts"
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$stage = Join-Path $OutDir "stage"
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

function Publish([string]$project, [string]$name, [bool]$selfContained) {
    $dir = Join-Path $stage $name
    Remove-Item -Recurse -Force $dir -ErrorAction SilentlyContinue
    dotnet publish (Join-Path $root $project) -c Release -r win-x64 --self-contained:$selfContained -o $dir
    if ($LASTEXITCODE -ne 0) { throw "publish of $project failed" }
    # The web UI served to browsers needs blazor.web.js next to the WPF exe.
    if ($project -like "*App.Windows" -and -not (Test-Path (Join-Path $dir "wwwroot/_framework/blazor.web.js"))) {
        throw "$name is missing wwwroot/_framework/blazor.web.js"
    }
    $zip = Join-Path $OutDir "$name.zip"
    Remove-Item -Force $zip -ErrorAction SilentlyContinue
    Compress-Archive -Path (Join-Path $dir "*") -DestinationPath $zip
    Write-Host "wrote $zip"
}

Publish "src/BleSnifferStudio.App.Windows" "ble-sniffer-studio-app-win-x64" $true
Publish "src/BleSnifferStudio.App.Windows" "ble-sniffer-studio-app-win-x64-fdd" $false
Publish "src/BleSnifferStudio.Cli" "ble-sniffer-studio-cli-win-x64" $true
Remove-Item -Recurse -Force $stage
