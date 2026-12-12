# Checking a diagnosis

[繁體中文](zh-tw/diagnosis.md)

## Inspect a running WPF debug window

Use the [source build instructions](https://github.com/Evanlau1798/wpf-devtools-mcp#try-the-wpf-source-build) to launch your own local .NET 10 WPF debug app with `Start-WpfDebugApp.ps1` or enable the SDK in a chosen window. Launch mode loads the inspector in the child process and offers only the main window. This requires a framework-dependent, non-optimized development build. An app already running without diagnostics cannot be inspected through this workflow.

MCP approval settings belong to the host. DevTools does not show a second prompt. The SDK checks the server executable path. Both frameworks check the user SID, integrity SID and Windows session (Process.SessionId). Use the same interactive desktop. Separate logons within one Windows session are outside the tested isolation boundary. Other clients that can run that server as you can also read enabled windows.

When the task specifies a process or window, pass the known `processId`, `windowHandle` or both to `connect`. This also works with `framework="winui"`. These constraints only narrow the enabled candidates. If you get `TargetNotEnabled`, keep the original app running and stop. Do not drop the constraints or start another app. A successful WPF connection reports `wpf-sdk` for an explicit host or `wpf-launch` for the debug launcher. Rebuild the server and inspector together.

Match each argument name in `tools/list` exactly, including case. Legacy arguments such as `windowFilter` and `selectionStrategy` return `UnknownArgument`. Identify the intended window before retrying with supported identifiers.

1. Call `connect()` for automatic discovery. A single window returns a `targetId`. If you receive `AmbiguousTarget`, match the known process ID and window handle and call `connect(choiceId)` within 60 seconds. If unsure, stop. No titles or executable paths are included.
2. Call `get_ui_summary(targetId)`. Use the button name and location to disambiguate. Each new summary invalidates the previous element IDs. A truncated result cannot establish absence.
3. Call `get_interaction_readiness(targetId, elementId)`. Inspect the effective state and the property source of each reported ancestor. A coerced child value alone cannot identify the cause. The command remains unevaluated.
4. Call `disconnect(targetId)` to end the connection. The SDK can still accept a new connection until the window closes or, with SDK integration, the developer cancels the listener. Connections expire after 30 minutes.

## An enabled card does nothing

Use `get_ui_summary(targetId, kind="commands")` to find WPF ButtonBase controls with a direct command binding, including unnamed cards. Identify the intended control by its type and visual location. Locations are local to this summary. If several controls match and you cannot distinguish them, stop.

For these element IDs, `get_interaction_readiness` also reports the command binding status, a simple binding path when available, and whether a command is present. A card can be enabled while the binding reports `PathError` and `hasCommand=false`. Compare the data context assignment and the path in the app source. Neither the caption nor the command parameter is returned. The inspector never calls `CanExecute` or `Execute`. Verify actual navigation independently.

## Check the same field after a source change

For WPF, call `get_ui_summary(targetId, kind="boundText")`, then `get_binding(targetId, elementId)` on a named bound TextBlock. This replaces earlier button IDs. Reacquire IDs after a change of row. The SDK may return up to 256 characters of the text target value. Enable it only in a trusted development app with appropriate data.

`bindingStatus` and `bindingPath` describe the current simple binding. Compare a `PathError` with the source declaration. A null intermediate object can give the same symptom. The inspector does not walk the source or run the getter again. `visibleText` is a target value after layout checks, not pixel verification. Clipped, trimmed, inactive or unsupported fields can have a null result. Check `textState` before interpreting a blank.

`textState="UnresolvedSource"` means the inspector could not verify the source row. The result describes the binding on the control once, without returning its text or enabling a getter. Rows can change before the first read and still have the same broken path. Request a fresh summary before another check. Verify the data row separately.

An `Active` binding can still show stale text. Repeat the read after each independently driven action and check the displayed value against the expected state. A single observation cannot prove a change notification occurred.

### Optional source comparison

Only when the task calls for comparing a displayed value with its source, check `sourceReadAvailable` in the latest `get_binding` response. A development app must have marked that exact public `int` or `decimal` property with `[InspectableNumber]`. Use only fast, side-effect-free getters. Unmarked properties and arbitrary member paths are unavailable.

If available, `read_binding_number(targetId, elementId)` **executes application code on the UI thread**. Request it within one minute. One attempt consumes that element ID for source reads, even on a getter exception. Cancelling cannot undo a getter already running. Do not retry automatically. Basic binding reads still work.

## Check a WinUI 3 field

Use a trusted local, unpackaged C# Debug project built for Windows x64. Install the [official WinApp 0.8.0 x64 package](https://github.com/microsoft/WinAppCli/releases/tag/v0.8.0) in a trusted directory. Keep the package together. Build the project first. Run the [companion launcher](https://github.com/Evanlau1798/wpf-devtools-mcp#try-winui-3) alongside the registered server with PowerShell 7.4 or later. It starts a new headless DevTools session, never attaches to an existing process and keeps a temporary process record in the writable server directory. Stopping the launcher revokes discovery. The app and its Microsoft DevTools component stay loaded until the app exits.

Use a single visible window, a uniquely named static TextBlock and a unique, explicit AutomationId for the record. Use development data only. The direct parent and grandparent must be Grid, StackPanel, Border, RelativePanel or CommunityToolkit SwitchPresenter. Avoid recycled templates and controls that rebind in place. An element handle cannot identify an unannounced change to a business object.

1. Call `connect(framework="winui")`. When ambiguous, use the known window's choiceId with the same framework within 60 seconds. Never choose by display order.
2. Call `select_winui_field(targetId, name="CounterText", automationId="CounterDisplay")` for the [official sample](https://github.com/microsoft/WinAppCli/tree/v0.8.0/samples/winui-unpackaged-app). This verifies the structure by x:Name and checks the record key. Keep the returned elementId. The server checks the key again on reads.
3. Request `read_winui_field(targetId, elementId, field="text")` while the counter is on screen. Before a click, the sample shows `Count: 0`. If a field disappears, request `regionVisibility` (grandparent), `parentVisibility` or `visibility` (the field) individually. A collapsed ancestor can hide a locally visible child. Separate reads are observations at different times.
4. Call `disconnect(targetId)` before switching frameworks. Reconnect after restarting an app and select the new instance. Missing WinApp, invalid results, timeout or a changed window require checking the setup first. WPF runs independently.

The server uses the official experimental Surface.list and VisualTree.enumerate operations locally to identify a unique path. VisualTree.query processes the complete property chain of one selected element in memory per query. Reading text also checks the two containers, the record key, visibility and the on-screen accessibility element. Only the requested field is returned with its references. The server does not log the tree or property collection. A host can retain the requested result. A visible state alone does not prove that the field is unobscured.

## Verify the correction

A missing order total can have different causes. In WPF a binding path might contain a typo. In WinUI 3 an ancestor might have collapsed after the field was displayed. A blank region alone cannot distinguish these cases.

After a separately authorized source change and rebuild, select the new process. Check two distinct orders, a neighboring field and a field that should remain hidden. Confirm that the corrected value is visible on the intended row. A stale element reference or a successful build cannot establish that.

[Back to platform status](index.md)
