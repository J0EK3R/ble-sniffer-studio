<#
.SYNOPSIS
  Starts the published Windows app with --simulate and checks that the window and the BlazorWebView come up.
.DESCRIPTION
  Expands the self-contained ZIP written by publish-windows.ps1, starts ble-sniffer-studio-app.exe with
  --simulate --startup-log, then waits for /healthz and for the startup-log milestones window-shown,
  webview-initialized and ui-rendered. Finally it closes the main window normally and expects exit code 0.
  Fails (exit 1) when the app exits early, logs an error (instead of showing the dialog), does not reach a milestone
  in time or does not end after the close request. Needs an interactive desktop session (windows-latest has one) and
  the WebView2 runtime. Port 8780 (the MCP default) must be free.
#>
param(
    [string]$Zip = "artifacts/ble-sniffer-studio-app-win-x64.zip",
    [int]$TimeoutSeconds = 90
)
$ErrorActionPreference = "Stop"
$work = Join-Path ([IO.Path]::GetTempPath()) ("studio-smoke-" + [guid]::NewGuid())
$log = Join-Path $work "startup.log"
Expand-Archive -Path $Zip -DestinationPath (Join-Path $work "app")
$exe = Join-Path $work "app/ble-sniffer-studio-app.exe"
foreach ($file in "wwwroot/index.html", "wwwroot/_framework/blazor.web.js", "wwwroot/_framework/blazor.webview.js") {
    if (-not (Test-Path (Join-Path $work "app/$file"))) { throw "published app lacks $file" }
}
# settings of a throw-away profile so the run neither reads nor writes the runner's real configuration
$env:APPDATA = Join-Path $work "appdata"
New-Item -ItemType Directory -Force -Path $env:APPDATA | Out-Null

$proc = Start-Process -FilePath $exe -ArgumentList "--simulate", "--startup-log", "`"$log`"" -PassThru
function Fail([string]$message) {
    Write-Host "---- startup log ----"
    if (Test-Path $log) { Get-Content $log | Write-Host }
    if (-not $proc.HasExited) { $proc.Kill() }
    throw $message
}
function Logged([string]$text) { (Test-Path $log) -and ((Get-Content $log -Raw) -match [regex]::Escape($text)) }

$deadline = (Get-Date).AddSeconds($TimeoutSeconds)
$healthy = $false
while ($true) {
    if ($proc.HasExited) { Fail "app exited early with code $($proc.ExitCode)" }
    if (Logged "error:") { Fail "app reported a startup error" }
    if (-not $healthy) {
        try { $healthy = (Invoke-RestMethod "http://127.0.0.1:8780/healthz" -TimeoutSec 2).ok } catch { }
    }
    if ($healthy -and (Logged "ui-rendered")) { break }
    if ((Get-Date) -gt $deadline) { Fail "timeout: healthz=$healthy, ui-rendered=$(Logged 'ui-rendered')" }
    Start-Sleep -Milliseconds 500
}
foreach ($milestone in "window-shown", "webview-initialized", "navigation-completed") {
    if (-not (Logged $milestone)) { Fail "milestone $milestone missing" }
}
Write-Host "app is up: healthz ok, UI rendered"
[void]$proc.CloseMainWindow()
if (-not $proc.WaitForExit(20000)) { Fail "app did not end after the close request" }
if ($proc.ExitCode -ne 0) { Fail "app ended with exit code $($proc.ExitCode)" }
Write-Host "app closed normally"
Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
