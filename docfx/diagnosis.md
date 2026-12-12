# Checking a diagnosis

[繁體中文](zh-tw/diagnosis.md)

## Inspect a running WPF debug window

Use the [source build instructions](https://github.com/Evanlau1798/wpf-devtools-mcp#try-the-wpf-source-build) to launch your own local .NET 10 WPF debug app with `Start-WpfDebugApp.ps1` or enable the SDK in a chosen window. Launch mode loads the inspector in the child process and offers only the main window. This requires a framework-dependent, non-optimized development build. An app already running without diagnostics cannot be inspected through this workflow.

MCP approval settings belong to the host. DevTools does not show a second prompt. The SDK checks the server executable path and Windows user session. Other clients that can run that server as you can also read enabled windows.

1. Call `connect()`. A single window returns a `targetId`. If you receive `AmbiguousTarget`, match the known process ID and window handle and call `connect(choiceId)` within 60 seconds. If unsure, stop. No titles or executable paths are included.
2. Call `get_ui_summary(targetId)`. Use the button name and location to disambiguate. Each new summary invalidates the previous element IDs. A truncated result cannot establish absence.
3. Call `get_interaction_readiness(targetId, elementId)`. Inspect the effective state and the property source of each reported ancestor. A coerced child value alone cannot identify the cause. The command remains unevaluated.
4. Call `disconnect(targetId)` to end the connection. The SDK can still accept a new connection until the window closes or, with SDK integration, the developer cancels the listener. Connections expire after 30 minutes.

## An enabled card does nothing

Use `get_ui_summary(targetId, kind="commands")` to find WPF ButtonBase controls with a direct command binding, including unnamed cards. Identify the intended control by its type and visual location. Locations are local to this summary. If several controls match and you cannot distinguish them, stop.

For these element IDs, `get_interaction_readiness` also reports the command binding status, a simple binding path when available, and whether a command is present. A card can be enabled while the binding reports `PathError` and `hasCommand=false`. Compare the data context assignment and the path in the app source. Neither the caption nor the command parameter is returned. The inspector never calls `CanExecute` or `Execute`. Verify actual navigation independently.

## Check the same field after a source change

For WPF, call `get_ui_summary(targetId, kind="boundText")`, then `get_binding(targetId, elementId)` on a named bound TextBlock. This replaces earlier button IDs. Reacquire IDs after a change of row. The SDK may return up to 256 characters of the text target value. Enable it only in a trusted development app with appropriate data.

`bindingStatus` and `bindingPath` describe the current simple binding. Compare a `PathError` with the source declaration. A null intermediate object can give the same symptom. The inspector does not walk the source or run the getter again. `visibleText` is a target value after layout checks, not pixel verification. Clipped, trimmed, inactive or unsupported fields can have a null result. Check `textState` before interpreting a blank.

An `Active` binding can still show stale text. Repeat the read after each independently driven action and check the displayed value against the expected state. A single observation cannot prove a change notification occurred.

### Optional source comparison

Only when the task calls for comparing a displayed value with its source, check `sourceReadAvailable` in the latest `get_binding` response. A development app must have marked that exact public `int` or `decimal` property with `[InspectableNumber]`. Use only fast, side-effect-free getters. Unmarked properties and arbitrary member paths are unavailable.

If available, `read_binding_number(targetId, elementId)` **executes application code on the UI thread**. Request it within one minute. One attempt consumes that element ID for source reads, even on a getter exception. Cancelling cannot undo a getter already running. Do not retry automatically. Basic binding reads still work.

### Verify the correction

A missing order total can have different causes. In WPF a binding path might contain a typo. In WinUI 3 an ancestor might have collapsed after the field was displayed. A blank region alone cannot distinguish these cases.

After a separately authorized source change and rebuild, select the new process. Check two distinct orders, a neighboring field and a field that should remain hidden. Confirm that the corrected value is visible on the intended row. A stale element reference or a successful build cannot establish that.

[Back to platform status](index.md)
