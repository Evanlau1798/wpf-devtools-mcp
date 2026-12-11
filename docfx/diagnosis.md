# Checking a diagnosis

[繁體中文](zh-tw/diagnosis.md)

The following examples describe acceptance criteria for the new debugger. They are not commands to run against a production app.

## Preserve the running WPF session

1. Choose the app and confirm the scope of inspection. Cancel if the process or window is unclear.
2. Locate the specific button. Two controls with the same label must be disambiguated.
3. Inspect the effective state of the button and its ancestors. Include the source of a blocking value. A coerced child value alone cannot identify the parent responsible.
4. Report command state as unknown if it has not been evaluated. A diagnostic must not invoke the command to fill that gap.

## Check the same field after a source change

A missing order total can have different causes. In WPF a binding path might contain a typo. In WinUI 3 an ancestor might have collapsed after the field was displayed. A blank region alone cannot distinguish these cases.

After a separately authorized source change and rebuild, select the new process. Check two distinct orders, a neighboring field and a field that should remain hidden. Confirm that the corrected value is visible on the intended row. A stale element reference or a successful build cannot establish that.

[Back to platform status](index.md)
