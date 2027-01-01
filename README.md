# Watchdog TM V5.0.0

Windows x64 temperature monitoring server from MicroBrain. The self-contained ASP.NET Core application runs as the WatchdogTM Windows Service and is accessed through a browser on the local network.

![Watchdog TM dashboard with sample data](docs/screenshots/dashboard-5.0.0.jpg)

## Install

Download `Watchdog-TM-Server-5.0.0-Setup.exe` from the GitHub release, or extract it from `Watchdog-TM-5.0.0.zip`. Run the installer as administrator, then open http://localhost:5081. Other devices on the local network use http://SERVER-IP:5081. A fresh installation prompts for an administrator password locally. Existing server installations retain their configuration, password, license and history.

Keep the server powered and awake. Closing the browser does not stop monitoring. Configure verified RTU/TCP settings and temperature registers; live operation requires a signed TM license. The runtime contains public verification material only, never the supplier private key.

## Features

- Dashboard that first says whether every temperature is in range, lists alarms and sensors without readings, and shows the last 24 hours of each sensor against its limits; day and night colors, computer and phone.
- Modbus RTU/TCP temperature acquisition (FC03/FC04).
- Optional sending of High / Low alarm limits to a prepared Delta DVP PLC (FC16), off by default and limited to D408-D599. See [V4.8.0 release notes](docs/Release-4.8.0.md).
- Persistent live mode; controller and sensor edits apply automatically.
- Per-sensor software high/low thresholds with red/yellow blinking cards.
- Web alarm acknowledgement, per-sensor activation delays and hysteresis to reduce repeated alerts; see [alarm management](docs/Alarm-management.md).
- Phone push notifications for high alarm, low alarm and return to normal through the ntfy app, with automatic retry; off by default. See [V4.7.0 release notes](docs/Release-4.7.0.md).
- Trends with quick/custom periods up to one year, zoom, hover details, min/average/max and selectable chart intervals.
- Configurable recording intervals from one second to one day. Recording faster does not increase controller polling speed.
- SQLite history retained without automatic sample deletion; CSV and Excel export of all stored data from PLC history and combined trends; Excel marks high temperatures red and low temperatures yellow; PDF report with trend chart and percentages of normal, high and low readings; the legacy single-sensor export retains its 31-day limit.
- Local password authentication, backup/restore, and signed product-specific capacity licensing.

SMTP software alarm notifications are available and disabled by default. Backup restore intentionally returns to demonstration mode. The server is intended for a trusted local network; no public internet endpoint is configured. Physical commissioning remains specific to the customer's controller, wiring and register map.

## Build and test

Use Windows x64, .NET SDK 10 and Inno Setup 6. Initial restore requires NuGet access. Customers do not need the SDK.

```powershell
./build-server.ps1
dotnet build tests/Watchdog.TM.Tests.csproj -c Release -m:1 -nr:false
dotnet tests/bin/Release/net10.0-windows/Watchdog.TM.Tests.dll
dotnet run --project tests/Watchdog.TM.Web.Tests -c Release -m:1
```

The installer is written to `artifacts/`. `src/Watchdog.TM.Web` shares core models, storage, transport and license verification with `src/Watchdog.TM`. The WPF desktop source and its documentation are retained for legacy reference; the server installer is the current release. Supplier tool source is separate from the customer runtime. Tests create temporary signing keys in memory.

See [server setup](docs/Server-setup.md) and [V5.0.0 release notes](docs/Release-5.0.0.md). Earlier release notes remain available in `docs/`, and every earlier installer stays on the GitHub Releases page; see [rollback](docs/Rollback.md) to return to V4.9.0, V4.8.1, V4.8.0, V4.7.0, V4.6.0, V4.5.1, V4.5.0, V4.4.1, V4.3.10, V4.3.9, V4.3.8, V4.3.7, V4.3.6, V4.3.5, V4.3.4 or older.

## Customer Help
Open Help to view or download the bundled PDF. About shows version and installation details. The guide is packaged at src/Watchdog.TM.Web/wwwroot/help/Watchdog-TM-Help.pdf and also included in the release ZIP. Regenerate it on a Python environment with ReportLab using tools/documentation/build_help.py.
