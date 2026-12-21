# RDP icon monitor

A Windows 11 x64 tray app that replaces the icons of `msrdc.exe` connection windows by exact, case-insensitive window title. It watches window creation/title events, reconciles periodically, and recovers icons reset by the client. It does not reconnect sessions or change taskbar grouping.

## Feature showcase

**Icon replacement**

<img src="docs/images/taskbar.png" width="816" alt="Windows 11 taskbar with a blue RDP cloud, teal D1, green D2, orange QA, purple B and red P icons">

**Session dock**

<img src="docs/images/session-dock.png" width="255" alt="Session dock with an accent bar beside Dev 1, inactive QA and Terminal rows, no minimize button for Production, and a pink highlight on Team chat">

## Build and run

Build on Windows 11 x64 with the .NET 10 SDK and Windows SDK 10.0.26100. The unpackaged app uses WinUI 3 (Windows App SDK 2.7.2) for its host and optional session dock, and the native Windows shell for the tray icon and menu. Text rendering requires the installed Segoe UI Variable font.

```powershell
dotnet restore .\RdpIconMonitor.slnx
dotnet test .\tests\RdpIconMonitor.Tests\RdpIconMonitor.Tests.csproj
dotnet publish .\src\RdpIconMonitor\RdpIconMonitor.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:PublishTrimmed=false -o .\publish
.\publish\RdpIconMonitor.exe
```

To check the dock interactively, exit the monitor first, then run `.\tests\Test-SessionDock.ps1 -Executable .\publish\RdpIconMonitor.exe` on a Windows desktop. It uses a temporary configuration and local test window to check the font after a row is added, minimized-row layout, closing and reopening the last dock, and graceful shutdown. It does not require an RDP connection. For an RDP check, keep a windowed connection focused while dragging and collapsing the dock on each display; typing should still go to the connection. Check activate/minimize separately.

### GitHub Actions build

`.github\workflows\build.yml` builds on pushes, pull requests, and manual dispatch. Download the **RdpIconMonitor-win-x64** artifact from the workflow run.

The artifact contains a self-contained single `RdpIconMonitor.exe`, `config.example.json`, and `published.marker`. Extract all files together into a stable folder before running the executable. No separate .NET or Windows App Runtime installation is required. The EXE extracts its bundled dependencies, including WinUI and the rendering libraries, to the per-user temporary directory on first launch. Leave the marker next to the EXE for login startup.

The default configuration is `%LOCALAPPDATA%\RdpIconMonitor\instances.json`. First launch creates an empty configuration, leaving all connection windows untouched. Use **Open configuration** in the tray menu, or choose a file explicitly:

```powershell
.\publish\RdpIconMonitor.exe --config "E:\status-bar-icon\config.example.json"
```

The example enables the local session dock and has editable icon colors, icon text, and dock labels for the connection names from the smoke test. Choosing that example applies its styles to matching windows and displays the dock.

Only one monitor instance runs per Windows desktop session. Stop it with **Exit and restore icons** in the tray, or:

```powershell
.\publish\RdpIconMonitor.exe --stop
```

The stop command signals graceful shutdown; it does not forcibly kill the process. If a live window cannot be restored, the app remains in the tray with an error and retries.

## Rules

```json
{
  "dock": {
    "enabled": true,
    "showOnAllMonitors": true
  },
  "hostApps": [
    {
      "name": "Copilot App",
      "process": "github",
      "label": "Copilot",
      "hue": 220,
      "enabled": true
    },
    {
      "name": "Microsoft Teams",
      "process": "ms-teams",
      "label": "Teams",
      "hue": 230,
      "taskbarAlerts": true,
      "enabled": true
    },
    {
      "name": "Outlook",
      "process": "olk",
      "label": "Outlook",
      "hue": 210,
      "enabled": true
    }
  ],
  "instances": [
    {
      "name": "remote-foo",
      "label": "Remote Foo",
      "hue": 300,
      "smallText": "R",
      "largeText": "F"
    },
    {
      "name": "remote-bar",
      "label": "Remote Bar",
      "hue": 150,
      "smallText": "R",
      "largeText": "B"
    },
    {
      "name": "local-baz",
      "label": "Local Baz",
      "hue": 250,
      "smallText": "L",
      "largeText": "Z"
    }
  ]
}
```

| Field | Meaning |
|---|---|
| `name` | Required exact full title; comparison ignores case. Every matching `msrdc.exe` window receives the rule. |
| `hue` | Optional finite OKLCH hue in degrees, normalized modulo 360. Missing/null keeps original colors. |
| `smallText` | Optional left-hand text run. |
| `largeText` | Optional right-hand text run. |
| `label` | Optional compact session-dock label; defaults to `name`. |
| `hostApps` | Optional array of local applications shown in the dock. Missing/null is empty. |
| `hostApps[].name` | Required unique logical dock name. |
| `hostApps[].process` | Required process name without `.exe`; all processes in the current desktop session are considered. |
| `hostApps[].enabled` | Optional. Includes the host app in dock enumeration and display when true; defaults to true. Disabled apps are omitted entirely. |
| `hostApps[].label` | Optional dock label; defaults to `name`. |
| `hostApps[].hue` | Optional OKLCH hue for the dock label, normalized modulo 360. |
| `hostApps[].taskbarAlerts` | Optional. Highlights the row after a taskbar flash until its window is activated; defaults to false. |
| `dock.enabled` | Optional. Enables the host-side session dock. Missing/false has no startup or UI effect. |
| `dock.showOnAllMonitors` | Optional. Shows one dock near each monitor's clock/taskbar area instead of only the primary monitor. |

Missing, null, empty, or whitespace-only text is absent. One populated field replaces the cloud by itself; both absent keep the cloud. Text must be single-line and supported by Segoe UI Variable. Unknown fields, invalid types, and duplicate names are rejected.

Edits reload automatically, including save-by-rename. A valid reload is rendered before activation. Invalid JSON, invalid rules, or unsupported glyphs leave the previous rules active and report a rejected reload. Removing a rule from valid JSON restores previously matched windows. Deleting/breaking the entire file is a rejected reload, not a request to remove all rules; use `"instances": []` instead.

## Icon rendering

- Uses all eight supplied native SVG templates: 16, 20, 24, 32, 40, 48, 64, and 256 pixels. Templates are embedded; rebuild to pick up SVG changes.
- A hue override rotates all colored rectangle gradient stops equally in OKLCH, anchored to the original `#0078D4` stop. Lightness is preserved; out-of-sRGB-gamut colors reduce chroma instead of clamping channels independently.
- Text uses the installed **Segoe UI Variable** font at genuine **Bold (`wght=700`)**. The font file is not bundled.
- Small and large text share a baseline, appear left-to-right, and use a **0.72:1** size ratio. There is **no inserted gap**; ordinary glyph side bearings and spaces supplied in the fields still apply.
- The combined ink bounds are centered within the middle rectangle, with **8% of the rectangle side length as padding on every side**. Text shrinks uniformly to fit without wrapping or truncating.
- Text retains the cloud's light-gray-to-white gradient and the two original shadow components. The filter region is resized to avoid clipping the new glyph geometry.
- DPI-dependent window icon dimensions are rendered separately. Intermediate dimensions use the next larger SVG template.

Tiny icons and long labels can fit geometrically but become unreadable; short labels work best.

## Session dock prototype

The optional always-on-top dock reuses the monitor's existing `msrdc.exe` enumeration and can include local applications from `hostApps`. Apps with `enabled: false` are excluded from host-window enumeration, display, and taskbar alerts. For each matching local process, only `Process.MainWindowHandle` is eligible; secondary, pop-up, and notification windows are ignored. Each screen shows only configured sessions with a visible matching window that meaningfully intersects that screen; closed, hidden, off-screen, and unconfigured windows are omitted. A visible minimized window remains associated with its historical screen bounds.

Each task starts with a vertical indicator, followed by the window icon and `label` (or `name`) in the configured hue. Only the foreground window gets a long system-accent indicator. Other running windows have short gray indicators. Select a task to restore and activate that window, or use the minus button to minimize it. A minimized task fills the row without a minus button.

With `taskbarAlerts` enabled, a Windows shell flash for the app's main window triggers a short pulse, then a persistent attention tint and indicator until activation. If Windows animation effects are off, the indicator appears without pulsing. This is not an unread-message counter. The dock shows status artwork included in the window icon, but Windows does not expose separate taskbar badges through the window icon API. Shell notifications are best-effort; registration failures are logged without interrupting monitoring.

When an opted-in window first appears, the dock also checks for attention already shown on the Windows 11 taskbar. It checks again after six seconds if needed because Explorer can delay reporting the status until flashing ends. This startup recovery requires a unique taskbar button matching the application's Windows app ID or executable path and English accessibility text such as "Attention requested". If Explorer doesn't expose a match, the dock still responds to new flashes. It does not read messages or infer attention from an unread count.

The dock anchors to the bottom-right of each monitor's working area until manually moved. Drag the **Session dock** header to reposition it within that area. Use its chevron to collapse or expand the list.

To opt in, add `"dock": { "enabled": true, "showOnAllMonitors": true }` at the root. The dock is deliberately local-only and disabled by default; existing configurations remain valid and incur no overlay startup when the setting is absent or false.

This is a host-side compatibility prototype. Exclusive/full-screen RDP can hide host windows despite `TopMost`, Windows may restrict foreground activation, and user policy or privilege boundaries can prevent activation. The dock cannot provide in-session keyboard shortcuts, and windows blocked behind another process's topmost surface may not be reachable until RDP leaves full screen. Run the monitor and `msrdc.exe` at the same privilege level.

## Previews and exported icons

Render without monitoring or modifying windows:

```powershell
.\publish\RdpIconMonitor.exe --render-only .\config.example.json .\artifacts\preview
```

The output contains `instance-N.ico` with all eight sizes, individual PNGs and transformed SVGs, `manifest.json` mapping filenames to rules, and a native-size `contact-sheet.png`. Generated outputs at the chosen path are overwritten on repeated export.

The app uses individual owned HICONs for the small/large window slots; an eight-frame ICO is an export, not a promise that assigning one handle exposes every frame to Explorer.

## Tray and login

The tray provides configuration access/reload, pause/resume, diagnostics, login startup, and graceful exit.

**Pause** restores original icons; **Resume** reconciles current windows. Errors appear in the tray and in `%LOCALAPPDATA%\RdpIconMonitor\monitor.log`; repeated identical log messages are rate-limited.

**Start at login** is opt-in. Enable it from the published executable in a stable folder. The app writes only its own `RdpIconMonitor` value under the current user's Run key, quoting both executable and configuration paths. Disabling it removes only that value. An existing entry pointing to another executable is not removed or overwritten. Build, first launch, and render-only mode do not register startup.

## Limitations and cleanup

`WM_SETICON` also affects title-bar/Alt+Tab icons where the client uses the window icons; this is not a taskbar-only customization. Unmatched windows and unrelated processes remain untouched.

Run at the same privilege level as the connection windows if Windows denies cross-process messages. The app does not auto-elevate or inject code. A hung/closed target is reported without stalling the tray interface.

Normal pause, rule removal, retitle away from a matching rule, and graceful exit restore managed icon slots without overwriting newer external replacements. Borrowed original handles are never destroyed. Generated handles remain alive while referenced by managed windows, including after ambiguous message timeouts.

Forced termination, a crash, or system shutdown can bypass cleanup. Exit from the tray or use `--stop` rather than killing the process. If the tool was forcibly terminated and a session icon is wrong, restarting the connection window/client can reset it.

The original PowerShell extraction and smoke-test scripts remain available as diagnostics.
