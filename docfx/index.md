# WPF DevTools MCP

[繁體中文](zh-tw/index.md)

This project is being rebuilt. **There is no installable release yet.** Earlier beta packages and configuration instructions refer to a retired implementation. Do not run a cached installer to try the new version.

## What the first diagnostic should answer

A save button is disabled. Restarting the app would lose the current selection. You can select your running WPF Debug project and let an agent inspect the button in the same window. All three WPF modes can inspect command bindings and named bound TextBlocks. The MCP host manages approvals. DevTools opens no extra windows.

For example, the button might have an effective `IsEnabled` value of `false` while a parent grid has a local value of `false`. That explains one restriction. It does not show who wrote the value, whether another condition also applies, or how a command would respond.

[See how we will check a diagnosis](diagnosis.md)

## Platform status

| Platform | Planned first check | Availability |
| --- | --- | --- |
| WPF | Inspect a disabled control, then verify a binding repair on a rebuilt app | In development |
| WinUI 3 | Check container visibility in WinApp or published validation errors in an SDK form | [Source build workflow](diagnosis.md) with WinApp 0.8.0 or 0.9.0, the development SDK or both in one window |

The [source repository](https://github.com/Evanlau1798/wpf-devtools-mcp) contains development work. Publication of these pages does not indicate that a debugger has been released.
