# Checking a diagnosis

[繁體中文](zh-tw/diagnosis.md)

## Inspect a running WPF debug window

The source build supports windows that explicitly started the preview SDK. MCP approval settings belong to the host. DevTools does not show a second prompt. The SDK checks the server executable path and Windows user session. Other clients that can run that server as you can also read enabled windows.

1. Call `connect()`. A single window returns a `targetId`. If you receive `AmbiguousTarget`, match the known process ID and window handle and call `connect(choiceId)` within 60 seconds. If unsure, stop. No titles or executable paths are included.
2. Call `get_ui_summary(targetId)`. Use the button name and location to disambiguate. Each new summary invalidates the previous element IDs. A truncated result cannot establish absence.
3. Call `get_interaction_readiness(targetId, elementId)`. Inspect the effective state and the property source of each reported ancestor. A coerced child value alone cannot identify the cause. The command remains unevaluated.
4. Call `disconnect(targetId)` to end the connection. The SDK can still accept a new connection until the developer cancels the listener or closes the window. Connections expire after 30 minutes.

## Check the same field after a source change

A missing order total can have different causes. In WPF a binding path might contain a typo. In WinUI 3 an ancestor might have collapsed after the field was displayed. A blank region alone cannot distinguish these cases.

After a separately authorized source change and rebuild, select the new process. Check two distinct orders, a neighboring field and a field that should remain hidden. Confirm that the corrected value is visible on the intended row. A stale element reference or a successful build cannot establish that.

[Back to platform status](index.md)
