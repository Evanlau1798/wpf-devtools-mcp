# WPF DevTools MCP

A Windows desktop debugger for agents and developers. The first question we are testing is simple. **Which control disabled this button in the running app?**

This repository is a fresh implementation. There is no installable release here yet. Earlier beta installers and environment variables do not apply to this tree.

- **WPF** — the first milestone is a read-only inspection of a running app. The agent should locate the exact element, report the effective property value and identify the blocking ancestor without invoking command logic.
- **WinUI 3** — the planned workflow uses Microsoft WinApp DevTools where it can safely scope a query. Support depends on verifying the result in an existing app after a source change.

Read the [documentation](https://wpf-mcptools.evanlau1798.com/) or [繁體中文文件](https://wpf-mcptools.evanlau1798.com/zh-tw/).

## Build the documentation

Use the .NET 10 SDK and PowerShell from the repository root.

```powershell
dotnet tool restore
dotnet tool run docfx docfx/docfx.json --warningsAsErrors
./scripts/ci/Test-DocFxDocumentation.ps1 -RepoRoot .
```

## License

Apache-2.0. See [LICENSE](LICENSE) and [NOTICE](NOTICE).
