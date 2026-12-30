# WPF DevTools MCP

A Windows desktop debugger for agents and developers. The first question we are testing is simple. **Which control disabled this button in the running app?**

This repository is a fresh implementation. There is no installable release here yet. Earlier beta installers and environment variables do not apply to this tree.

- **WPF** — the source build can inspect named buttons in a debug window. It reports effective `IsEnabled` and ancestor values without evaluating commands. Request `kind="boundText"` in the summary to inspect a named TextBlock with `get_binding`. This can return target text, so use appropriate development data.
- **WPF property diagnostics** — choose an element from `get_visual_tree`. Use `get_bindings` for a control or subtree, `get_dp_value_source` for the winning source and `get_dp_metadata` for the actual control type. All three WPF modes can inspect [registered properties](https://wpf-mcptools.evanlau1798.com/reference/tools/). On .NET 10, reuse `qualifiedProperty` to distinguish custom properties with the same name. A nonrecursive query for a single element and property can show stored `pathSegments` without calling the source getters. After a WPF style trigger switches, check `unresolvedExpressions` even when both alternatives display the same text.
- **WPF trees** — use `get_logical_tree` with `compareVisual=true` to find a control's content owner, pair duplicate names by object identity and see the template parts on the visual path.
- **WPF XAML** — `get_namescope` checks actual name registrations, including aliases and realized template instances. `serialize_to_xaml` reconstructs a bounded layout fragment. Read the omissions for protected content, dynamic values and custom control types.
- **WPF appearance** — check the applied style, theme and BasedOn layers with `get_applied_styles`. Use `get_template_tree` on the owning control to inspect realized parts and distinguish them from application content. `get_triggers` separates stored condition matches from the effect of each setter.
- **WPF resources** — `get_resource_chain` shows the current lookup order for a string key and can verify a local `DynamicResource` on a selected property. Compare it with the effective value. The first matching dictionary can differ from the one used earlier. With `reportedStaticResources`, the WPF SDK can also identify the dictionary your app reported for a Button’s Width or Height during startup. A report is not proof of its current value source.
- **Scrolling** — `scroll_to_element` checks one viewport by default. For a WPF or WinUI 3 SDK selection inside exactly two ScrollViewers, look for `nestedScroll` and pass `nested=true`. Check both the inner and outer bounds. The request can run application code.
- **Layout** — call `get_layout_info` on a WPF or WinApp tree element to compare requested and reported sizes. On WPF, check `pathValid`, then use `get_clipping_info` to locate an ancestor clip or a scroll viewport. Other elements can still cover the result.
- **Highlight** — use `highlight_element` to outline a WPF element or a named WinUI SDK element for two seconds. Reuse its ID with `duration=0` to clear the outline early.
- **WPF element image** — when you need the pixels of one control, request `element_screenshot` with its current ID. The host receives an offscreen PNG that can include visible child content. Use development data you can share. Check [image limits](https://wpf-mcptools.evanlau1798.com/diagnosis.html#capture-a-wpf-element) before requesting a large subtree.
- **WPF DataContext** — use `get_viewmodel` on a selected element to follow inheritance and local overrides to the window. Check public property declarations without running getters or commands.
- **WPF layout changes** — use `set_dp_value` or `clear_dp_value` on an observed property with a fresh `changeId` and `expectedValue`. Read the winning source again before restoring. Changes can run application code and affect layout beyond the selected element.
- **Style and layout** — Use `[left, top, right, bottom]` for WPF margin, padding and border thickness edits. `override_style_setter` applies a WPF style variant to a single element or restores its original style. `invalidate_layout` requests one measure pass for WPF or a selected WinUI 3 SDK element. Check the settled size using `get_layout_info`.
- **Observe changes** — `watch_dp_changes` records a selected numeric or Boolean property on WPF or WinUI 3 SDK for up to one minute. Read ordered changes with a cursor and check for overwritten entries. If your STDIO client handles custom notifications, use `action="follow"` on this watch or a routed-event trace to receive batches during a brief request. On WPF with `watchBindingStatus` (.NET 10) or `watchSynchronousBindingStatus` (.NET 8), use [`watch_binding_status`](docfx/reference/tools/index.md#when-the-size-stays-the-same) over STDIO to check for fallback even when the effective width or height stays the same.
- **Routed events** — `trace_routed_events` observes visits from one selected WPF or WinUI 3 SDK element. `get_event_handlers` lists WPF registrations, or just the app’s `WinUiRoutedHandler` subscriptions on WinUI. A WinUI list is always partial. When `focusRoutes` is available, both tools support `GettingFocus` and `LosingFocus`. Check `cancel` separately from `handled` at each visit. Update the server before the SDK. With WinApp `eventDeclaration`, `declarationOnly=true` checks a selected TextBlock’s `BringIntoViewRequested` attribute. A handler wired in XAML may already have been removed. A handler added in code may never have appeared in XAML. When requested, `fire_routed_event` can raise one synthetic WPF event. Check application effects independently.
- **Binding retention** — `find_binding_leaks` samples one selected property for up to 60 seconds. Check `bindingRetention` first. If WPF or the WinUI 3 SDK advertises `bindingRows`, repeat `sampleRows=true` on each call and reselect the same visual after changing rows. This mode samples on request only. For WinUI, reselect the same `sdkName` directly. Selecting a different field ends the observation. Generated list rows are not eligible. A surviving source and explicit definition are evidence to investigate, never proof of a leak.
- **Rendering** — `get_render_stats` samples UI-thread callbacks for one second and counts visuals in the selected window. Monitoring can change scheduling. Screen frame rate remains unknown.
- **Binding updates** — use `force_binding_update` only when an exact `get_bindings` query offers the intended direction. This can execute application code and affect other fields. Check both endpoints independently. Never auto-retry.
- **Model properties** — follow `nextCursor` with `get_viewmodel` on a WPF selection or a WinUI SDK named element. For one known non-sensitive Int32, Boolean or Decimal field, an exact query may offer a single-use `readId` for `read_viewmodel_property`. This runs application code with possible side effects.
- **Model changes** — only use `modify_viewmodel` for an explicitly intended edit. Supply the latest `writeId` from a single-field read, its expected value and a replacement of the same type. Check storage, notifications and UI independently. Never repeat or undo automatically.
- **ViewModel commands** — with `modelCommands`, use `get_commands` on a WPF tree element or WinUI SDK `sdkName` selection. It lists public ICommand declarations, including commands without buttons. Request `evaluate_commands` only when you intend to run application code. It calls named getters and CanExecute on the UI thread, which can have side effects. It never calls Execute. For both evaluation and execution, a `decimalCommandParameter` connection accepts `parameter={"decimal":"12.30"}`. A bare `"12.30"` remains a string. Update the server before rebuilding apps with the new SDK.
- **Command execution** — when `connect` advertises `executeCommand`, request an exact command name with `get_commands`. Only an explicitly intended action should use its one-time `executionId` with `execute_command`. It can cause irreversible changes. Check the app outcome independently and never auto-retry.
- **WPF validation** — use `get_validation_errors` for one element or the realized window. Check `errors` for published validation failures and `bindingIssues` for pending reads, uncommitted edits and path or update failures. For a single element, `observe=true` takes six snapshots with a 200 ms pause between them. Check `samples` for intermittent issues and `current` for the last read. The tool omits messages and leaves validation to the app.
- **WinUI 3** — the same server supports a fixed TextBlock and two containers in an unpackaged debug app launched with Microsoft WinApp 0.8.0 or 0.9.0. Use `get_dp_value_source` on one selected tree node or field for Width or Visibility. It reports the current value and source (Default, Style or Local). On TextBlock.Width it can also confirm an ordinary Binding. Local alone cannot distinguish a literal, a resource or a compiled binding. With `widthDeclaration`, use `get_resource_chain` on a selected TextBlock with `propertyName="Width"` and a simple key. The result compares a verified XAML declaration, not the dictionary order or the active source. For just the binding evidence, look for `widthBinding`. Use `name` and `automationId` to select the field, then call `get_bindings` for `Width`. With `bindingDeclaration`, add `declarationOnly=true` for `Width` or `Text`. This compares the built TextBlock’s XAML with the selected instance. It reports a literal, `Binding` or `x:Bind` and an explicit mode, never whether updates still arrive. Button also supports a local Height and a Width reported as Animation. For a Button, request Style or Template for the source alone. A default Style property can coexist with an implicit style. On visible text, `textBinding` can confirm an ordinary binding. A compiled `x:Bind` and a literal can both report `Unknown`.

Read the [documentation](https://wpf-mcptools.evanlau1798.com/) or [繁體中文文件](https://wpf-mcptools.evanlau1798.com/zh-tw/).

Use `get_visual_tree(targetId)` to locate repeated controls by their parents. Follow `nextCursor` with only `targetId` and `cursor`. WinUI tree IDs identify visuals only. A visual can keep its handle across a data change.

Use `get_visual_count(targetId)` for a WPF window or a WinUI DevTools surface. Supply a current `elementId` to measure a subtree. The count includes the root and realized template parts. Virtualized items without a visual do not contribute.

**Need HTTP for a single debugging session?** The [optional local event transport](docfx/reference/tools/index.md#local-event-transport) serves seven tools for one Host-selected window. Use a private owner pipe and a fresh in-memory key. Use Streamable HTTP (`2026-07-28`, `2025-11-25` or `2025-06-18`) or legacy SSE (`2024-11-05`). The full STDIO catalog remains the default.

## Try the WPF source build

For an existing .NET 8 project, follow [Inspect a .NET 8 WPF app](#inspect-a-net-8-wpf-app). For .NET Framework 4.8, start with the [CLR4 SDK](#inspect-a-net-framework-48-wpf-app).

Use Windows x64 and .NET 10. Run `dotnet restore --locked-mode` and `dotnet build --no-restore`. Register the absolute path of `src/WpfDevTools.Mcp.Server/bin/Debug/net10.0-windows/WpfDevTools.Mcp.Server.exe` with your MCP host over STDIO.

**Already running and cannot restart?** For your own trusted local .NET 10 x64 WPF development project, leave the app and its MCP server running. From the host, start a PowerShell 7.2+ job for the specific project output. No project edits or startup settings are needed.

```powershell
./src/WpfDevTools.Mcp.Server/bin/Debug/net10.0-windows/Select-WpfDebugProject.ps1 -ApplicationPath 'C:\dev\Orders\bin\Debug\net10.0-windows\Orders.exe'
```

Wait for the selection receipt. Pass its process and window to `connect`. In `wpf-attach` mode, use the default button summary, `kind="commands"` for command bindings or `kind="boundText"` for text bindings. You can read the existing text target with `get_binding`. Source getter calls through `read_binding_number` are unavailable. One server can hold one live selection at a time. Stop the selection job before changing projects. The host can supply its known `-ServerProcessId` if several servers are running. Do not guess.

The project must have one running instance, one C# project with `UseWPF`, an unoptimized framework-dependent build with symbols under `bin/<configuration>/<framework>` (for .NET 10, `x64/` may follow `bin/` and `/win-x64` may follow the Windows target framework), and .NET diagnostics available. Only the WPF main window is eligible. If Windows reports no main handle, keep just that window visible, including when `ShowInTaskbar` is false. Optimized, single-file and other runtimes are outside this workflow.

The fixed Inspector from this installation runs in the app and may remain loaded until exit. Stopping the selection job, closing the window or ending the selected MCP server revokes access. The selection lasts at most 30 minutes. Disconnect ends one conversation with the window. Reconnecting in the same job returns a new target ID.

**Starting a new debugging run?** Launch your own framework-dependent .NET 10 WPF debug build from PowerShell 7.2 or later. Keep the matching `.runtimeconfig.json` next to the executable. If it is missing or unreadable, use the original build output. Copying that file from a different app cannot make a .NET Framework 4.8 executable compatible.

```powershell
./src/WpfDevTools.Mcp.Server/bin/Debug/net10.0-windows/Start-WpfDebugApp.ps1 -ApplicationPath 'C:\dev\Orders\bin\Debug\net10.0-windows\Orders.exe'
```

The [managed startup hook](https://github.com/dotnet/runtime/blob/main/docs/design/features/host-startup-hook.md) is scoped to this launch. The app keeps the inspector until exit. The first loaded main window is available to the adjacent server. An app already running without diagnostics remains untouched. Use a non-optimized development build. The launcher refuses to start if another startup hook or a WPF debug launch is already configured. It uses the executable directory and passes no command-line arguments.

For an explicit SDK integration instead, reference `WpfDevTools.Inspector`. From the loaded window's dispatcher, start `WpfInspectionHost.ListenAsync(window, serverExecutable, stopToken)` once with the same absolute executable path. Observe the returned task for errors. It completes on closure or cancellation. Keep this out of production builds.

An SDK app can mark a fast, side-effect-free public `int` or `decimal` property with `[InspectableNumber]` in its debug build. Only `read_binding_number` invokes that getter, once per eligible element ID. The basic workflow works without this optional feature.

Your host manages tool approvals. DevTools opens no confirmation or selection window. The SDK checks the connecting process path in the same Windows user session. Anyone able to run that server under your account can use the enabled endpoint. Keep the installation and the account trusted.

Use `get_processes()` for WPF or `get_processes(framework="winui")` to list advertised debug windows without selecting one. Use `ping(targetId)` to check an existing connection when needed. WPF answers on the target Dispatcher. WinUI checks the connected WinApp surface, SDK Dispatcher or both. With both connected, `elapsedMs` includes a Dispatcher check on each side of the surface probe. `processStartMs` measures the return of `Process.Start`, not CLI readiness. It is part of `cliElapsedMs`, which is part of `surfaceElapsedMs`. Do not add them.

If WPF lists more than one window, use the known window's `choiceId` within one minute. A new inspection registration invalidates the old choice even when the window stays open. On `StaleChoice`, ask for a fresh list. Older WPF hosts cannot identify their registration; connect with the known `processId` and `windowHandle` together. Never guess from the title.

Use `connect()`, then `get_ui_summary(targetId)` and `get_interaction_readiness(targetId, elementId)`. If the task names a specific process or window, pass its known `processId` or `windowHandle` to `connect` in either framework. Preserve these constraints on retries. A target that has not enabled diagnostics will not be selected. If the button has no name or looks enabled but does nothing, run `get_ui_summary(targetId, kind="commands")`. Use the control type and location to identify the right entry, then repeat the readiness check with its new ID. End with `disconnect(targetId)`. See the [diagnosis guide](https://wpf-mcptools.evanlau1798.com/diagnosis.html) for ambiguous targets and limits.

## Try WinUI 3

A normally started development window can opt into `WpfDevTools.WinUI`. Call `WinUiInspectionHost.ListenAsync(window, serverPath, stopToken, form)` after the window loads. Supply a `WinUiValidation` form with registered TextBoxes and publish results from the app's own validator. See the [SDK setup and example](https://wpf-mcptools.evanlau1798.com/diagnosis.html). No WinApp installation is needed for this path.

If the WinUI SDK advertises `buttonState`, select a built-in `Button` by `sdkName` and call `get_interaction_readiness`. A disabled hit-test flag on an ancestor can explain why an enabled button ignores the pointer. This does not check for overlays or send input.

With just `WinUiInspectionHost.ListenAsync(window, serverPath, stopToken)`, you can locate a control by name. Call `connect(framework="winui")` and check for `namedElements` and `highlightElement`. Call `select_winui_field(targetId, sdkName="SaveButton")`, then `highlight_element(targetId, elementId)` with the returned ID. Use the same ID with `get_layout_info` or `get_clipping_info` when the SDK advertises `layoutInfo` or `clippingInfo`. Use a unique, loaded name outside text input and item containers. This requires no per-control registration.

If the app already holds references to named template members, it can declare a `WinUiNameMap` after loading. Select the owner by `sdkName` and use `get_namescope(targetId, elementId)` when the SDK advertises `declaredNames`. This reports only the app's declarations. It does not invoke `FindName` or prove native registration.

For a built-in SDK selection with `propertyMetadata`, try `get_dp_metadata(targetId, elementId, propertyName="Grid.Row")`. A default of 0 is independent of the row that the element currently occupies. WPF-specific flags stay null. With `layoutBindings`, query `get_bindings` for a writable layout property such as `Width` or `Visibility`. The absence of an ordinary expression does not rule out `x:Bind`.

If a list loads but the wrong item is selected, check for `listBindings`. Call `select_winui_field(targetId, listName="Orders")`, then `get_bindings` on that ID for `ItemsSource`, `SelectedItem` or `SelectedIndex`, one at a time. This works on a named ListView, ListBox or ComboBox without returning any rows or the current selection.

With `layoutValues`, `get_dp_value_source` on a built-in SDK selection separates the current value, animation base, local slot and ordinary binding evidence. For example, the current width can be 81.5 while its base remains 41.5 and the binding is still present. The SDK does not identify the winning source or offer an edit.

With `explicitStyles`, call `get_applied_styles(targetId, elementId)` on the SDK selection to compare the explicitly assigned Style and its BasedOn chain. An implicit style can affect a control even when this list is empty. With `templateBindings`, `get_template_tree` can show connected template parts whose existing `TemplatedParent` binding refers to that exact control. It never applies a template to obtain parts.

If the SDK advertises `serializeToXaml`, call `serialize_to_xaml(targetId, elementId)` with the ID from `sdkName`. The fragment shows supported content and observed layout, not source XAML. Check `nodes[].omissions`: a missing width can mean a detected binding, while a number can still come from `x:Bind`.

If the SDK advertises `bindings` and `viewModel`, reuse that selection. For a Button, ask `get_bindings(targetId, elementId, propertyName="Command")`. If it shows a DataContext binding to `Save`, check the declaration with `get_viewmodel(targetId, elementId, propertyName="Save")`. These two queries do not evaluate the command. For a path such as `Row.Amunt`, `clrPath.publicGetters=[true,false]` points to a missing public getter on the declared row type. Check the spelling before investigating notifications. A missing Binding expression leaves the origin unknown, including possible `x:Bind`.

For a registered form, check `providers` for `customValidation`. Read the form with `get_validation_errors(targetId)`, or use `select_winui_field(targetId, validationKey="Amount")` and request just that field. For a problem that clears before you can inspect it, call `get_validation_errors` with that field's ID and `observe=true`. Compare the six `samples` with `current`. A pending or canceled check isn't a clean validation result. Only the app's published issues are visible, not native binding failures. WinApp and the SDK share one window ID when used together. Their element IDs are separate.

To distinguish states with the same effective value, register a layout root and one group already held by your app using `WinUiVisualStates`. With the `visualStates` capability, call `select_winui_field(targetId, rootKey="Main")` and pass its `elementId` to `get_triggers`. Compare `setterPaths` in declaration order, for example `["Width"]` versus `["Width", "Height"]`. A path does not identify the target or prove which setter won. For responsive layouts, compare `adaptiveTriggers` with `current`. A threshold of zero differs from an unavailable dimension. Older SDKs can omit paths and thresholds. Update the server before the SDK.

The SDK tracks inherited data changes even if a parent handles the notification. Reselect a field or state root after a data or local source change. Call `Invalidate()` if the same objects start representing a different record without an observable change.

To check the SDK against the local server on Windows x64 with the Windows App SDK 1.8 runtime, run the following after the solution build. The check creates its own offscreen WinUI window and starts a dedicated STDIO server.

```powershell
dotnet restore tests/WinUI/ContextChecks --locked-mode
dotnet build tests/WinUI/ContextChecks --no-restore
$server = (Get-Item -LiteralPath ./src/WpfDevTools.Mcp.Server/bin/Debug/net10.0-windows/WpfDevTools.Mcp.Server.exe).FullName
dotnet run --no-build --project tests/WinUI/ContextChecks -- $server
dotnet run --no-build --project tests/WinUI/ContextChecks -- $server --state-check
dotnet run --no-build --project tests/WinUI/ContextChecks -- $server --path-check
```

### Use WinApp for visual and text queries

Build a trusted local Windows x64 unpackaged C# Debug project. Use the same server registration and PowerShell 7.4 or later. Point the launcher at the complete [official WinApp CLI 0.9.0 x64 package](https://github.com/microsoft/WinAppCli/releases/tag/v0.9.0) or [official WinApp CLI 0.8.0 x64 package](https://github.com/microsoft/WinAppCli/releases/tag/v0.8.0). For a Debug-Unpackaged build, add `-Configuration Debug-Unpackaged`. Keep `winapp.exe` and both DevTools DLLs from the same package. The `winapp` entry in `connect` → `providers` reports the CLI version. For an existing window, use the same package that enabled it.

```powershell
./src/WpfDevTools.Mcp.Server/bin/Debug/net10.0-windows/Start-WinUiDebugApp.ps1 -Project 'C:\dev\Sample\Sample.csproj' -WinApp 'C:\tools\WinApp\winapp.exe'
```

Keep this job open while using `connect(framework="winui")`, `select_winui_field` and `read_winui_field`. WinApp processes one selected element's full property set locally for each property query. The server returns the requested field and does not save the collection. See the [WinUI workflow and limits](https://wpf-mcptools.evanlau1798.com/diagnosis.html). The WPF workflow does not require WinApp.

To check a dedicated test installation, build and launch the [unchanged unpackaged sample](https://github.com/microsoft/WinAppCli/tree/v0.8.0/samples/winui-unpackaged-app) with this script. Leave the counter visible and untouched. In a second PowerShell session run the following from the repository root. Close the sample when the test exits. The check expects CLI 0.8.0 by default. For CLI 0.9.0, add `-ExpectedWinAppVersion 0.9.0` to the check command.

```powershell
./tests/WinUI/CheckSample.ps1 -ServerPath './src/WpfDevTools.Mcp.Server/bin/Debug/net10.0-windows/WpfDevTools.Mcp.Server.exe'
```

### Keep a running WinUI 3 window

For a running app with WinApp DevTools already enabled, keep the MCP server running. Select the sole WinUI desktop window while it is visible. A second WinUI window, including a hidden one, prevents selection. Use the verified PID and the HWND from the app or its sole WinApp surface. The process main handle can belong to a native input indicator. This selection lasts up to 30 minutes and supports read-only visual tree, count and layout queries. See [existing window selection](https://wpf-mcptools.evanlau1798.com/reference/tools/#inspect-a-running-winapp-window) for external permissions and revocation.

```powershell
./src/WpfDevTools.Mcp.Server/bin/Debug/net10.0-windows/Start-WinUiDebugApp.ps1 -WinApp 'C:\tools\WinApp\winapp.exe' -ProcessId 1234 -WindowHandle 5678
```

## Compare private Release builds

From the repository root, use PowerShell 7.4+ on Windows x64 with the .NET 10 SDK. Finish the build before staging. This copies the server, launchers and SDK assemblies to `tmp/preview/slot-first` without registering a host or installing runtimes.

```powershell
dotnet restore --locked-mode
dotnet build --no-restore -c Release
$preview = ./scripts/ci/Invoke-PreviewLayout.ps1 -Stage -Name first
$preview.ManifestHash
./scripts/ci/Invoke-PreviewLayout.ps1 -Name first -VerifyHash $preview.ManifestHash
```

Keep the hash separately. Use `$preview.Server` for STDIO and the SDK listener. For another build choose another name. To switch back, verify the original slot, disconnect the current target and start a fresh session with the original paths. [How to switch builds](https://wpf-mcptools.evanlau1798.com/reference/tools/#private-builds)

## Inspect a .NET Framework 4.8 WPF app

On Windows x64, both x86 and x64 development apps targeting **net48** can use the same AnyCPU SDK and matching x64 .NET 10 STDIO server. Check the app's `architecture` in `get_processes` and `ping`. This preview checks Dispatcher responsiveness, counts realized visuals across one window and shows which ancestors can affect a named button’s `IsEnabled` state. Automatic launch and late attach remain unavailable for CLR4. Tested on a 4.8.1-family Windows installation. The original 4.8 runtime remains unverified. Even with an HTTP-enabled server, use STDIO for CLR4. HTTP and SSE return `Unsupported` on `connect` without issuing a target ID.

From the repository root in PowerShell 7.4+ with the .NET 10 SDK, choose an unused name and stop on errors.

```powershell
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet restore src/WpfDevTools.Wpf48 --locked-mode
dotnet build src/WpfDevTools.Wpf48 -c Release --no-restore
$slot = ./scripts/ci/Invoke-PreviewLayout.ps1 -Stage -Wpf48 -Name clr4
$slot.Server
$slot.Wpf48Sdk
$slot.ManifestHash
```

Keep the hash separately. Configure the MCP host to run `$slot.Server`. Add a development-only reference to the DLL at `$slot.Wpf48Sdk`. In the app, set `serverExe` to that same absolute server path and create a `CancellationTokenSource` named `stop`. Call once per loaded window on its UI thread.

```csharp
// In the window's Loaded handler. Keep this task for shutdown.
var listening = WpfDevTools.Inspector.WpfInspectionHost.ListenAsync(
    this, serverExe, stop.Token);
```

1. Run the app. Call `get_processes` with its process ID, then `connect` with the same `processId` and the intended `windowHandle`. Expect `wpf-sdk-net48`. Check `capabilities` for `namedButtons`, `isEnabled` and `visualCount`. Older SDKs may offer only `visualCount` or omit `buttonVisualCount`. For `Denied`, check window visibility and that both sides use the same server path. For `InvalidHandshake`, check the matching slot. If the new SDK gets `StaleTarget` on the initial connection, check whether the host is still running an older server.
2. Pass the returned `targetId` to `ping` and `get_visual_count`. Omit `elementId`. The total includes the root, template parts and realized collapsed descendants. Above 12,000 visuals you get `TreeLimit` without a partial count.
   - With `namedButtons` and `isEnabled`, call `get_ui_summary` with the same `targetId` and `kind` set to `buttons`. Use `location` to distinguish duplicate names. A true `truncated` flag can indicate skipped protected input, custom child accessors or a traversal limit.
   - Pass `targetId` and the chosen `elementId` to `get_interaction_readiness`. Read `path` from the button up. This checks `IsEnabled` only. It never calls `CanExecute` and cannot prove clickability. Select again after refreshing the summary, moving the control or changing rows. CLR4 does not expose binding, command or visual tree queries.
   - With `buttonVisualCount`, pass the same `targetId` and the button’s `elementId` to `get_visual_count`. Expect `rootKind` to be `element`. Custom visual child accessors in the subtree return `TreeUnavailable` without a total. Request a fresh summary after `StaleElement`.
3. `disconnect` ends one connection. To withdraw the window while the app stays open, call `stop.Cancel()` and `await listening` before disposing the token source. Closing the window also stops listening. The SDK assembly can remain loaded. Reconnect with a fresh target after any disconnect or the 30-minute session limit.
4. After withdrawal, call `get_processes` with the same `processId` and `windowHandle`. Check for an empty `windows` list and `truncated: false`. If you create the window in a static `Main`, pass that instance instead of `this`. See the [complete window check](tests/Wpf48/WindowChecks/Program.cs) for startup, error handling and shutdown.

### Check the CLR4 window lifecycle

With the matching `$slot` from above, run the following checks separately from other window tests. They open a test window, run the specified server over STDIO, verify button selection and the effect of enabling a parent, check the count after adding two visuals and withdraw the listener while the window remains open.

```powershell
dotnet restore tests/Wpf48/WindowChecks --locked-mode
dotnet build tests/Wpf48/WindowChecks -c Release --no-restore
dotnet run --project tests/Wpf48/WindowChecks -c Release --no-build -- $slot.Server
dotnet build tests/Wpf48/WindowChecks -c Release --no-restore -p:WindowChecksArchitecture=x86
& ./tests/Wpf48/WindowChecks/bin/x86/Release/net48/WindowChecks.exe $slot.Server
./tests/PreviewLayout.Checks.ps1 -Wpf48
```

## Inspect a .NET 8 WPF app

You can select a running app or launch an existing Debug executable without changing the project. To choose a window from your code, embed the SDK. All three paths require a trusted, self-contained Windows x64 WPF development build on **.NET 8.0.34**. [.NET 8 is out of support](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core). Keep these tools out of production.

Run these commands from the repository root with PowerShell 7.4+ and the .NET 10 SDK. Stop on errors and choose a fresh slot name each time.

```powershell
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet restore src/WpfDevTools.Wpf8 --locked-mode
dotnet build src/WpfDevTools.Wpf8 -c Release --no-restore
$slot = ./scripts/ci/Invoke-PreviewLayout.ps1 -Stage -Wpf8 -Name wpf8
$slot.Server
$slot.Wpf8Sdk
$slot.ManifestHash
```

Save the hash separately. Register `$slot.Server` as the test host's STDIO command. Choose one of the following paths.

**Select an already running project.** Keep the affected window and the STDIO server running. In a separate PowerShell process, select the exact local executable. If several servers use this installation, add `-ServerProcessId` with the PID provided by your MCP host.

```powershell
$select = Join-Path (Split-Path $slot.Server) 'Select-WpfDebugProject.ps1'
& $select -ApplicationPath 'C:\dev\Orders\bin\Debug\net8.0-windows\win-x64\Orders.exe'
```

Use a single instance from `bin/<configuration>/net8.0-windows/win-x64` with symbols, optimizations off, runtime diagnostics enabled, one C# project declaring `UseWPF` and no DevTools SDK. Wait for the selection receipt. Pass its `processId` and `windowHandle` to `connect`. Expect `wpf-attach-net8`. Verify the main window with `ping`. All three paths offer the same limited .NET 8 tools.

For example, given this receipt, confirm the server PID belongs to your host and call `connect(processId=1234, windowHandle=5678)`. Substitute the values from your own receipt.

```json
{"mode":"wpf-attach-net8","processId":1234,"windowHandle":5678,"serverProcessId":9012}
```

Keep the selection job running. Reconnecting gives a new target ID. Stopping the job, closing the window or ending the selected server revokes access. The limit is 30 minutes. The loader stays in the app until exit.

**Start an unmodified development app.** Use the complete unoptimized build directory, including the matching runtime files. Replace the example path with your executable.

```powershell
$launcher = Join-Path (Split-Path $slot.Server) 'Start-WpfDebugApp.ps1'
$appId = & $launcher -ApplicationPath 'C:\dev\Orders\bin\Debug\net8.0-windows\win-x64\Orders.exe'
$appId
```

The launcher waits up to five seconds for the child's diagnostic endpoint before returning its PID. If startup is still in progress, check `get_processes(processId)` for that PID after the main window appears. If it is absent, stop and check the build. Call `connect(processId)` with the returned PID. Expect `wpf-launch-net8`. Only the first loaded main window is enabled. Confirm the PID, .NET 8.0.34 and X64 with `ping`. A process ID alone does not confirm a listener. Optimized apps may start without one. When redirecting launcher output, read the PID line without waiting for the app to close. The startup hook applies to this launch only. Close the main window to end access.

**Choose a window in your app.** In your development app, reference **only the DLL at `$slot.Wpf8Sdk`** from this slot. It includes the inspector and its JSON dependencies. Keep the app's JSON references unchanged.

From the window's `Loaded` handler, start the listener once on the UI thread. Set `serverExecutable` to the absolute path printed by `$slot.Server`. Use your own cancellation token or `CancellationToken.None` for the window lifetime. Handle errors from the returned task. It stays pending while the listener is available.

```csharp
await WpfDevTools.Inspector.WpfInspectionHost.ListenAsync(this, serverExecutable, stopToken);
```

With this SDK integration, run the app. Use `get_processes` and `connect` with the known process and window. Expect `wpf-sdk-net8`. Check `ping` for .NET 8.0.34 and X64. Follow the capabilities from `connect`. Inspect named buttons, their IsEnabled chain, visual counts, visual and logical trees, and changes to numeric and Boolean properties. After `Unsupported`, keep the connection and choose a supported tool. `disconnect` ends the session. Cancel the listener or close the window to stop accepting connections.

For all three connection modes, check `capabilities` in the `connect` result. With `bindings`, use `get_bindings(targetId, recursive=true)` for a window or `get_bindings(targetId, elementId, propertyName="Content")` for a selected button. Older SDKs may lack this capability.

For a selected element, check `dpValueSource` and `dpMetadata` separately. Pass the same `targetId`, `elementId` and `propertyName` (for example `Width` or `Grid.Row`) to `get_dp_value_source` and `get_dp_metadata`. Compare the winning source and current value with the type’s default. A bound Width can be 121 while its default is NaN. Both queries use the compatibility catalog. Object values such as Content are withheld. No edit ID is issued. Upgrade the server before the SDK.

With `passiveEvents`, use `get_event_handlers` and `trace_routed_events` on a visible selection. For example, check `eventName="Click"` on a button, then trace the same event while the app runs. Registrations and observed callbacks can differ. The .NET 8 profile never issues a `dispatchId` or supports `fire_routed_event`. Update the server first. An older server can return `StaleTarget` when connecting to the new .NET 8 SDK. An older SDK may connect without `passiveEvents`.

With `modelCommands`, call `get_commands(targetId, elementId)` to list public command properties, including unbound ones. Page with `nextOffset`. On .NET 8, `NotEvaluated` means that the getter and CanExecute have not run. No evaluation or execution IDs are offered.

With `commands`, call `get_ui_summary(targetId, kind="commands")` and use a returned button ID with `get_interaction_readiness` to check the binding path and status. With `boundText`, use `kind="boundText"` and pass a named TextBlock ID to `get_binding` for the target text and simple path. Each summary replaces earlier selections. Unresolved sources may provide only binding metadata once. .NET 8 does not offer source reads.

.NET 8 reports `coverage="wpf-catalog"` and only checks properties in the [compatibility catalog](docfx/reference/tools/index.md#compatibility-catalog). Check `unresolvedExpressions` and `skippedBranches`. Style bindings can remain unresolved, so an empty result cannot rule out bindings. Inspect the current expression status, mode and simple path. Path segment resolution and fallback use remain unknown in these queries. Queries do not offer update IDs or edits. With `watchSynchronousBindingStatus` over STDIO, a separate binding status watch can observe one local synchronous binding on a catalog property.

To check a disabled button, call `get_ui_summary(targetId)` and match the intended button by name and location. Pass its `elementId` to `get_interaction_readiness(targetId, elementId)`. Follow `path` from the button to its parents. A parent with `localValue=false` can disable a button even if the button has `localValue=true`.

The optional local HTTP build also works with the .NET 8 SDK. For that combination, add `-p:LocalHttp=true` to the solution restore and build above, then stage with `-LocalHttp -Wpf8`. Use the [private Host protocol](docfx/reference/tools/index.md#local-event-transport). After `connect`, use `ping`, `get_visual_tree`, `watch_dp_changes` and `disconnect`. Only use tools present in both the transport and the connected window. Use STDIO for the button summary and IsEnabled chain.

### Run the WPF 8 isolation checks

On a development machine with the prerequisites above, run these checks separately from other window tests. They open a test window, exercise the embedded inspector, and check that the app keeps JSON 8 and can release the inspector after cancellation.

```powershell
dotnet restore tests/Wpf8/IsolationChecks --locked-mode
dotnet build tests/Wpf8/IsolationChecks -c Release --no-restore
dotnet run --project tests/Wpf8/IsolationChecks -c Release --no-build
./tests/PreviewLayout.Checks.ps1 -Wpf8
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
