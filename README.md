# WPF DevTools MCP

A Windows desktop debugger for agents and developers. The first question we are testing is simple. **Which control disabled this button in the running app?**

This repository is a fresh implementation. There is no installable release here yet. Earlier beta installers and environment variables do not apply to this tree.

- **WPF** — the source build can inspect named buttons in a debug window. It reports effective `IsEnabled` and ancestor values without evaluating commands. Request `kind="boundText"` in the summary to inspect a named TextBlock with `get_binding`. This can return target text, so use appropriate development data.
- **WPF property diagnostics** — choose an element from `get_visual_tree`. Use `get_bindings` for a control or subtree, `get_dp_value_source` for the winning source and `get_dp_metadata` for the actual control type. All three WPF modes can inspect [registered properties](https://wpf-mcptools.evanlau1798.com/reference/tools/). On .NET 10, reuse `qualifiedProperty` to distinguish custom properties with the same name. A nonrecursive query for a single element and property can show stored `pathSegments` without calling the source getters.
- **WPF trees** — use `get_logical_tree` with `compareVisual=true` to find a control's content owner, pair duplicate names by object identity and see the template parts on the visual path.
- **WPF XAML** — `get_namescope` checks actual name registrations, including aliases and realized template instances. `serialize_to_xaml` reconstructs a bounded layout fragment. Read the omissions for protected content, dynamic values and custom control types.
- **WPF appearance** — check the applied style, theme and BasedOn layers with `get_applied_styles`. Use `get_template_tree` on the owning control to inspect realized parts and distinguish them from application content. `get_triggers` separates stored condition matches from the effect of each setter.
- **WPF resources** — `get_resource_chain` shows the current lookup order for a string key and can verify a local `DynamicResource` on a selected property. Compare it with the effective value. The first matching dictionary can differ from the one used earlier.
- **Layout** — call `get_layout_info` on a WPF or WinApp tree element to compare requested and reported sizes. On WPF, check `pathValid`, then use `get_clipping_info` to locate an ancestor clip or a scroll viewport. Other elements can still cover the result.
- **Highlight** — use `highlight_element` to outline a WPF element or a named WinUI SDK element for two seconds. Reuse its ID with `duration=0` to clear the outline early.
- **WPF element image** — when you need the pixels of one control, request `element_screenshot` with its current ID. The host receives an offscreen PNG that can include visible child content. Use development data you can share. Check [image limits](https://wpf-mcptools.evanlau1798.com/diagnosis.html#capture-a-wpf-element) before requesting a large subtree.
- **WPF DataContext** — use `get_viewmodel` on a selected element to follow inheritance and local overrides to the window. Check public property declarations without running getters or commands.
- **WPF layout changes** — use `set_dp_value` or `clear_dp_value` on an observed property with a fresh `changeId` and `expectedValue`. Read the winning source again before restoring. Changes can run application code and affect layout beyond the selected element.
- **Style and layout** — `override_style_setter` applies a WPF style variant to a single element or restores its original style. `invalidate_layout` requests one measure pass for WPF or a selected WinUI 3 SDK element. Check the settled size using `get_layout_info`.
- **Observe changes** — `watch_dp_changes` records a selected numeric property on WPF or WinUI 3 SDK for up to one minute. Read ordered changes with a cursor and check for overwritten entries.
- **Routed events** — `trace_routed_events` observes visits from one selected WPF or WinUI 3 SDK element. `get_event_handlers` lists WPF registrations for a selected element. When requested, `fire_routed_event` can raise one synthetic event. Check application effects independently.
- **Binding retention** — `find_binding_leaks` samples one selected property for up to 60 seconds. Check `bindingRetention` first. A surviving source and explicit definition are evidence to investigate, never proof of a leak.
- **Rendering** — `get_render_stats` samples UI-thread callbacks for one second and counts visuals in the selected window. Monitoring can change scheduling. Screen frame rate remains unknown.
- **Binding updates** — use `force_binding_update` only when an exact `get_bindings` query offers the intended direction. This can execute application code and affect other fields. Check both endpoints independently. Never auto-retry.
- **Model properties** — follow `nextCursor` with `get_viewmodel` on a WPF selection or a WinUI SDK named element. For one known non-sensitive Int32, Boolean or Decimal field, an exact query may offer a single-use `readId` for `read_viewmodel_property`. This runs application code with possible side effects.
- **Model changes** — only use `modify_viewmodel` for an explicitly intended edit. Supply the latest `writeId` from a single-field read, its expected value and a replacement of the same type. Check storage, notifications and UI independently. Never repeat or undo automatically.
- **ViewModel commands** — with `modelCommands`, use `get_commands` on a WPF tree element or WinUI SDK `sdkName` selection. It lists public ICommand declarations, including commands without buttons. Request `evaluate_commands` only when you intend to run application code. It calls named getters and CanExecute on the UI thread, which can have side effects. It never calls Execute.
- **Command execution** — when `connect` advertises `executeCommand`, request an exact command name with `get_commands`. Only an explicitly intended action should use its one-time `executionId` with `execute_command`. It can cause irreversible changes. Check the app outcome independently and never auto-retry.
- **WPF validation** — use `get_validation_errors` for one element or the realized window. Check `errors` for published validation failures and `bindingIssues` for pending reads, uncommitted edits and path or update failures. The tool omits messages and leaves validation to the app.
- **WinUI 3** — the same server supports a fixed TextBlock and two containers in an unpackaged debug app launched with Microsoft WinApp 0.8.0. Use `get_dp_value_source` on one selected tree node or field for Width or Visibility. It reports the current value and winning source (Default, Style or Local). Button also supports a local Height and a Width reported as Animation. For a Button, request Style or Template for the source alone. A default Style property can coexist with an implicit style. On visible text, `textBinding` can confirm an ordinary binding. A compiled `x:Bind` and a literal can both report `Unknown`.

Read the [documentation](https://wpf-mcptools.evanlau1798.com/) or [繁體中文文件](https://wpf-mcptools.evanlau1798.com/zh-tw/).

Use `get_visual_tree(targetId)` to locate repeated controls by their parents. Follow `nextCursor` with only `targetId` and `cursor`. WinUI tree IDs identify visuals only. A visual can keep its handle across a data change.

Use `get_visual_count(targetId)` for a WPF window or a WinUI DevTools surface. Supply a current `elementId` to measure a subtree. The count includes the root and realized template parts. Virtualized items without a visual do not contribute.

## Try the WPF source build

Use Windows x64 and .NET 10. Run `dotnet restore --locked-mode` and `dotnet build --no-restore`. Register the absolute path of `src/WpfDevTools.Mcp.Server/bin/Debug/net10.0-windows/WpfDevTools.Mcp.Server.exe` with your MCP host over STDIO.

**Already running and cannot restart?** For your own trusted local .NET 10 x64 WPF development project, leave the app and its MCP server running. From the host, start a PowerShell 7.2+ job for the specific project output. No project edits or startup settings are needed.

```powershell
./src/WpfDevTools.Mcp.Server/bin/Debug/net10.0-windows/Select-WpfDebugProject.ps1 -ApplicationPath 'C:\dev\Orders\bin\Debug\net10.0-windows\Orders.exe'
```

Wait for the selection receipt. Pass its process and window to `connect`. In `wpf-attach` mode, use the default button summary, `kind="commands"` for command bindings or `kind="boundText"` for text bindings. You can read the existing text target with `get_binding`. Source getter calls through `read_binding_number` are unavailable. One server can hold one live selection at a time. Stop the selection job before changing projects. The host can supply its known `-ServerProcessId` if several servers are running. Do not guess.

The project must have one running instance, one C# project with `UseWPF`, an unoptimized framework-dependent build with symbols under `bin/<configuration>/<framework>`, and .NET diagnostics available. Select only the main window. Optimized, single-file and other runtimes are outside this workflow.

The fixed Inspector from this installation runs in the app and may remain loaded until exit. Stopping the selection job, closing the window or ending the selected MCP server revokes access. The selection lasts at most 30 minutes. Disconnect ends one conversation with the window. Reconnecting in the same job returns a new target ID.

**Starting a new debugging run?** Launch your own framework-dependent .NET 10 WPF debug build from PowerShell 7.2 or later.

```powershell
./src/WpfDevTools.Mcp.Server/bin/Debug/net10.0-windows/Start-WpfDebugApp.ps1 -ApplicationPath 'C:\dev\Orders\bin\Debug\net10.0-windows\Orders.exe'
```

The [managed startup hook](https://github.com/dotnet/runtime/blob/main/docs/design/features/host-startup-hook.md) is scoped to this launch. The app keeps the inspector until exit. The first loaded main window is available to the adjacent server. An app already running without diagnostics remains untouched. Use a non-optimized development build. The launcher refuses to start if another startup hook or a WPF debug launch is already configured. It uses the executable directory and passes no command-line arguments.

For an explicit SDK integration instead, reference `WpfDevTools.Inspector`. From the loaded window's dispatcher, start `WpfInspectionHost.ListenAsync(window, serverExecutable, stopToken)` once with the same absolute executable path. Observe the returned task for errors. It completes on closure or cancellation. Keep this out of production builds.

An SDK app can mark a fast, side-effect-free public `int` or `decimal` property with `[InspectableNumber]` in its debug build. Only `read_binding_number` invokes that getter, once per eligible element ID. The basic workflow works without this optional feature.

Your host manages tool approvals. DevTools opens no confirmation or selection window. The SDK checks the connecting process path in the same Windows user session. Anyone able to run that server under your account can use the enabled endpoint. Keep the installation and the account trusted.

Use `get_processes()` for WPF or `get_processes(framework="winui")` to list advertised debug windows without selecting one. Use `ping(targetId)` to check an existing connection when needed. WPF answers on the target Dispatcher. WinUI checks the connected WinApp surface, SDK Dispatcher or both.

Use `connect()`, then `get_ui_summary(targetId)` and `get_interaction_readiness(targetId, elementId)`. If the task names a specific process or window, pass its known `processId` or `windowHandle` to `connect` in either framework. Preserve these constraints on retries. A target that has not enabled diagnostics will not be selected. If the button has no name or looks enabled but does nothing, run `get_ui_summary(targetId, kind="commands")`. Use the control type and location to identify the right entry, then repeat the readiness check with its new ID. End with `disconnect(targetId)`. See the [diagnosis guide](https://wpf-mcptools.evanlau1798.com/diagnosis.html) for ambiguous targets and limits.

## Try WinUI 3

A normally started development window can opt into `WpfDevTools.WinUI`. Call `WinUiInspectionHost.ListenAsync(window, serverPath, stopToken, form)` after the window loads. Supply a `WinUiValidation` form with registered TextBoxes and publish results from the app's own validator. See the [SDK setup and example](https://wpf-mcptools.evanlau1798.com/diagnosis.html). No WinApp installation is needed for this path.

With just `WinUiInspectionHost.ListenAsync(window, serverPath, stopToken)`, you can locate a control by name. Call `connect(framework="winui")` and check for `namedElements` and `highlightElement`. Call `select_winui_field(targetId, sdkName="SaveButton")`, then `highlight_element(targetId, elementId)` with the returned ID. Use the same ID with `get_layout_info` or `get_clipping_info` when the SDK advertises `layoutInfo` or `clippingInfo`. Use a unique, loaded name outside text input and item containers. This requires no per-control registration.

If the SDK advertises `bindings` and `viewModel`, reuse that selection. For a Button, ask `get_bindings(targetId, elementId, propertyName="Command")`. If it shows a DataContext binding to `Save`, check the declaration with `get_viewmodel(targetId, elementId, propertyName="Save")`. These two queries do not evaluate the command. A missing Binding expression leaves the origin unknown, including possible `x:Bind`.

For a registered form, check `providers` for `customValidation`. Read the form with `get_validation_errors(targetId)`, or use `select_winui_field(targetId, validationKey="Amount")` and request just that field. Check `state` and registration coverage before drawing conclusions. WinApp and the SDK share one window ID when used together. Their element IDs are separate.

To distinguish states with the same effective value, register a layout root and one group already held by your app using `WinUiVisualStates`. With the `visualStates` capability, call `select_winui_field(targetId, rootKey="Main")` and pass its `elementId` to `get_triggers`. The current state alone cannot prove which setter won.

The SDK tracks inherited data changes even if a parent handles the notification. Reselect a field or state root after a data or local source change. Call `Invalidate()` if the same objects start representing a different record without an observable change.

To check the SDK against the local server on Windows x64 with the Windows App SDK 1.8 runtime, run the following after the solution build. The check creates its own offscreen WinUI window and starts a dedicated STDIO server.

```powershell
dotnet restore tests/WinUI/ContextChecks --locked-mode
dotnet build tests/WinUI/ContextChecks --no-restore
$server = (Get-Item -LiteralPath ./src/WpfDevTools.Mcp.Server/bin/Debug/net10.0-windows/WpfDevTools.Mcp.Server.exe).FullName
dotnet run --no-build --project tests/WinUI/ContextChecks -- $server
```

### Use WinApp for visual and text queries

Build a trusted local Windows x64 unpackaged C# Debug project. Use the same server registration and PowerShell 7.4 or later. Point the launcher at the complete [official WinApp CLI 0.8.0 x64 package](https://github.com/microsoft/WinAppCli/releases/tag/v0.8.0). For a Debug-Unpackaged build, add `-Configuration Debug-Unpackaged`.

```powershell
./src/WpfDevTools.Mcp.Server/bin/Debug/net10.0-windows/Start-WinUiDebugApp.ps1 -Project 'C:\dev\Sample\Sample.csproj' -WinApp 'C:\tools\WinApp\winapp.exe'
```

Keep this job open while using `connect(framework="winui")`, `select_winui_field` and `read_winui_field`. WinApp processes one selected element's full property set locally for each property query. The server returns the requested field and does not save the collection. See the [WinUI workflow and limits](https://wpf-mcptools.evanlau1798.com/diagnosis.html). The WPF workflow does not require WinApp.

To check a dedicated test installation, build and launch the [unchanged unpackaged sample](https://github.com/microsoft/WinAppCli/tree/v0.8.0/samples/winui-unpackaged-app) with this script. Leave the counter visible and untouched. In a second PowerShell session run the following from the repository root. Close the sample when the test exits.

```powershell
./tests/WinUI/CheckSample.ps1 -ServerPath './src/WpfDevTools.Mcp.Server/bin/Debug/net10.0-windows/WpfDevTools.Mcp.Server.exe'
```

## Build the documentation

Use the .NET 10 SDK and PowerShell from the repository root.

```powershell
dotnet tool restore
dotnet tool run docfx docfx/docfx.json --warningsAsErrors
./scripts/ci/Test-DocFxDocumentation.ps1 -RepoRoot .
```

## License

Apache-2.0. See [LICENSE](LICENSE) and [NOTICE](NOTICE).
