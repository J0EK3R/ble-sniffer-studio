# Development

## Build and test

The .NET SDK 10 is required (`global.json` pins 10.0.x with roll forward). On a machine where `dotnet` is not on the
`PATH` set `DOTNET_ROOT` and `PATH` first.

```
dotnet build BleSnifferStudio.sln -c Release
dotnet test BleSnifferStudio.sln -c Release
```

No hardware is needed: every test runs against the simulated dongle (`BleSnifferStudio.Core.Simulation`). The CI
workflow (`.github/workflows/ci.yml`) builds and tests on Linux (x64 and arm64), Windows and macOS, and publishes and starts the apps ([platforms](platforms.md)).

## Solution layout

| Project | Role |
|---|---|
| `src/BleSnifferStudio.Core` | protocol, decoder, ring buffer, filters, configuration, dongle link, engine, recording, simulated dongle |
| `src/BleSnifferStudio.Dissectors` | vendor protocol dissectors (advertising based remote controls), plugged in by the host as a module |
| `src/BleSnifferStudio.Mcp` | MCP (JSON-RPC) dispatcher and the 16 tools, transport neutral |
| `src/BleSnifferStudio.Mqtt` | MQTT publisher |
| `src/BleSnifferStudio.UI` | Razor class library: pages, components, stylesheet (embedded); shared by browser and desktop |
| `src/BleSnifferStudio.App.Windows` | start project Windows: WPF window with BlazorWebView, WMI port enumerator |
| `src/BleSnifferStudio.App.Desktop` | shell shared by the Linux and macOS start projects: Photino.Blazor window, fallback, command line based file manager / clipboard |
| `src/BleSnifferStudio.App.Linux`, `App.MacOS` | thin start projects (entry point and the command lines of the system) |
| `src/BleSnifferStudio.Host` | composition root (`StudioApp`): ASP.NET Core / Kestrel, `/mcp`, `/healthz`, logging |
| `src/BleSnifferStudio.Cli` | start project for the headless command line (`ble-sniffer-studio`) |
| `tests/*` | unit and end-to-end tests, `tests/vectors` golden data generated from the Python bridge |

Dependency directions (checked by `ArchitectureTests`): `Cli, App.Windows, App.Desktop (App.Linux, App.MacOS on top) -> Host -> {Dissectors, Mcp, Mqtt, UI} -> Core`. Core depends on no
other project and has no ASP.NET or UI reference.

## Golden vectors

`tools/export-vectors.py` imports the Python bridge from a checkout (read only) and writes JSON files into
`tests/vectors`. The generated files are committed, so building and testing never needs Python. The manifest
records the Python package version and git commit.

```
python tools/export-vectors.py <path to ble-sniffer-bridge checkout>
```

## Versioning

The application version is hand-maintained semver in `Directory.Build.props` (`<Version>`); `StudioInfo.Version` reads it from the
assembly. Raise it in the same commit as the change: MAJOR for a breaking change, MINOR for a new function, tool, argument or
field, PATCH for a fix. It is shown in the UI navigation, `--version`, the MCP `serverInfo` and `status`, and the MQTT status.
There is no commit hash or build time in the application.

## Packages

| Package | Version | Licence | Use |
|---|---|---|---|
| Autofac | 9.3.4 | MIT | dependency injection container (Host composition) |
| Autofac.Extensions.DependencyInjection | 11.0.2 | MIT | Autofac as service provider of ASP.NET Core and the WebView |
| MQTTnet | 5.2.0.1603 | MIT | MQTT client |
| Microsoft.AspNetCore.App.Internal.Assets | 10.0.16 | MIT | `_framework/blazor.web.js` for the browser UI |
| Microsoft.AspNetCore.Components.WebView.Wpf | 10.0.130 | MIT | BlazorWebView in the Windows app |
| Photino.Blazor | 4.0.13 | Apache-2.0 | BlazorWebView of the Linux and macOS window (WebKitGTK / WKWebView); brings Photino.NET and Photino.Native (Apache-2.0) |
| Microsoft.AspNetCore.Components.WebView | 10.0.16 | MIT | Blazor in a web view (Linux / macOS window); raised from the 9.0.1 that Photino.Blazor asks for |
| Microsoft.Web.WebView2 (transitive) | 1.0.4314.35 | Microsoft licence file (BSD style, redistributable) | WebView2 control |
| System.Management | 10.0.16 | MIT | WMI port enumeration (Windows app) |
| bunit (tests only) | 2.15.2 | MIT | Razor component tests |
| Microsoft.Extensions.Validation (tests only) | 10.0.16 | MIT | pin of a bunit dependency with a known vulnerability in 10.0.13 |
| System.Security.Cryptography.ProtectedData | 10.0.16 | MIT | DPAPI for the stored MQTT password (Windows) |
| MQTTnet.Server (tests only) | 5.2.0.1603 | MIT | in-process broker for tests |
| Microsoft.Extensions.Logging.Abstractions | 10.0.16 | MIT | logging interfaces in Core |
| System.IO.Ports | 10.0.16 | MIT | serial port |
| Tomlyn | 2.11.6 | BSD-2-Clause | TOML configuration files |
| ZXing.Net | 0.16.11 | Apache-2.0 | QR code encoder for the MCP access code (UI project) and decoder in the tests; pure managed, no further dependencies |
| Markdig | 1.4.0 | BSD-2-Clause | Markdown to HTML for the in-app help (licence expression read from the package `.nuspec`; only the UI project references it) |
| Microsoft.NET.Test.Sdk (tests only) | 18.11.0 | MIT | test host |
| xunit.v3 (tests only) | 3.2.2 | Apache-2.0 | test framework |
| xunit.v3.assert (tests only) | 3.2.2 | Apache-2.0 | assertions in the shared test support library |
| xunit.runner.visualstudio (tests only) | 3.1.5 | Apache-2.0 | test adapter |

## Third party code and ideas

The structure of the in-app help (topics as embedded Markdown files, language chain chosen language then English, relative `.md` links
between topics, back and forward) is adapted from the help system of BrickController2 (MIT, Copyright (c) 2025 István Murvai,
Vít Německý and Contributors). No source code was copied: the implementation here is new (Blazor, raw HTML disabled, a link
whitelist), and BrickController2 and ble-sniffer-studio are both MIT licensed.

## Looking at the UI

`dotnet run --project src/BleSnifferStudio.Cli -- --simulate --no-auth` and open the page; the screenshots in
`docs/images` were taken with headless Chromium (Playwright) against the simulated dongle at device scale factor 2.

## App icon

A magnifier whose handle is a USB plug, with a packet trace in the lens. The drawings are `assets/icon/icon.svg` (48 px and larger) and
`assets/icon/icon-small.svg` (simplified, up to 40 px, also the favicon and the logo in the navigation). After a change run
`python tools/make-icons.py` (Pillow and Playwright) and commit the results: `icon.ico` (16 to 256 px; both executables, the window
and `/favicon.ico`) and `icon-128.png` (README). `icon-256.png` is the 256 px frame of `icon.ico` (extracted, for the macOS app icon). The build itself only uses the committed files.

## Dissectors

`docs/dissectors.md` explains how to add one. Tests live in `tests/BleSnifferStudio.Core.Tests/Dissection`; `AnalyzerRig`
replays firmware lines through the decoder and the analyzer with strict tree builders (a range outside its buffer
throws). The simulated GATT session (`ConnectionScenario`) is also the end-to-end fixture of the MCP and UI tests.
