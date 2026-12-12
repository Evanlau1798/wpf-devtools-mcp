# WPF DevTools MCP

A Windows desktop debugger for agents and developers. The first question we are testing is simple. **Which control disabled this button in the running app?**

This repository is a fresh implementation. There is no installable release here yet. Earlier beta installers and environment variables do not apply to this tree.

- **WPF** — the source build can inspect named buttons in a debug window. It reports effective `IsEnabled` and ancestor values without evaluating commands. Request `kind="boundText"` in the summary to inspect a named TextBlock with `get_binding`. This can return target text, so use appropriate development data.
- **WinUI 3** — the planned workflow uses Microsoft WinApp DevTools where it can safely scope a query. Support depends on verifying the result in an existing app after a source change.

Read the [documentation](https://wpf-mcptools.evanlau1798.com/) or [繁體中文文件](https://wpf-mcptools.evanlau1798.com/zh-tw/).

## Try the WPF source build

Use Windows x64 and .NET 10. Run `dotnet restore --locked-mode` and `dotnet build --no-restore`. Register the absolute path of `src/WpfDevTools.Mcp.Server/bin/Debug/net10.0-windows/WpfDevTools.Mcp.Server.exe` with your MCP host over STDIO.

For an existing framework-dependent .NET 10 WPF debug build, start your own app once from PowerShell 7.2 or later. Replace the example path with the local executable. No project edits are required.

```powershell
./src/WpfDevTools.Mcp.Server/bin/Debug/net10.0-windows/Start-WpfDebugApp.ps1 -ApplicationPath 'C:\dev\Orders\bin\Debug\net10.0-windows\Orders.exe'
```

The [managed startup hook](https://github.com/dotnet/runtime/blob/main/docs/design/features/host-startup-hook.md) is scoped to this launch. The app keeps the inspector until exit. The first loaded main window is available to the adjacent server. An app already running without diagnostics remains untouched. Use a non-optimized development build. The launcher refuses to start if another startup hook or a WPF debug launch is already configured. It uses the executable directory and passes no command-line arguments.

For an explicit SDK integration instead, reference `WpfDevTools.Inspector`. From the loaded window's dispatcher, start `WpfInspectionHost.ListenAsync(window, serverExecutable, stopToken)` once with the same absolute executable path. Observe the returned task for errors. It completes on closure or cancellation. Keep this out of production builds.

An SDK app can mark a fast, side-effect-free public `int` or `decimal` property with `[InspectableNumber]` in its debug build. Only `read_binding_number` invokes that getter, once per eligible element ID. The basic workflow works without this optional feature.

Your host manages tool approvals. DevTools opens no confirmation or selection window. The SDK checks the connecting process path in the same Windows user session. Anyone able to run that server under your account can use the enabled endpoint. Keep the installation and the account trusted.

Use `connect()`, then `get_ui_summary(targetId)` and `get_interaction_readiness(targetId, elementId)`. If the button has no name or looks enabled but does nothing, run `get_ui_summary(targetId, kind="commands")`. Use the control type and location to identify the right entry, then repeat the readiness check with its new ID. End with `disconnect(targetId)`. See the [diagnosis guide](https://wpf-mcptools.evanlau1798.com/diagnosis.html) for ambiguous targets and limits.

## Build the documentation

Use the .NET 10 SDK and PowerShell from the repository root.

```powershell
dotnet tool restore
dotnet tool run docfx docfx/docfx.json --warningsAsErrors
./scripts/ci/Test-DocFxDocumentation.ps1 -RepoRoot .
```

## License

Apache-2.0. See [LICENSE](LICENSE) and [NOTICE](NOTICE).
