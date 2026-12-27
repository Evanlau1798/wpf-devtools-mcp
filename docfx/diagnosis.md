# Checking a diagnosis

[繁體中文](zh-tw/diagnosis.md)

## Inspect a running WPF debug window

Keep one live project selection per server. Stop the previous selection job before switching projects.

For self-contained .NET 8.0.34, use the [running app instructions](reference/tools/index.md#inspect-a-net-8-wpf-app). For .NET 10, proceed as follows. If your app is already running, preserve the fault. Follow the [source build instructions](https://github.com/Evanlau1798/wpf-devtools-mcp#try-the-wpf-source-build) to select the local Debug output with `Select-WpfDebugProject.ps1` while the MCP server is active. Use one trusted, framework-dependent .NET 10 x64 WPF project with symbols and optimizations disabled. The host must know which server owns the selection. Use the process and main window in the receipt. When Windows reports no main handle, keep only the WPF main window visible. This also works with `ShowInTaskbar="False"`. An ordinary `connect` cannot enable a project.

In `wpf-attach` mode you can inspect named buttons, command bindings and named bound TextBlocks in the same window. Choose `buttons`, `commands` or `boundText` in `get_ui_summary`. Follow the matching steps below. The inspector reports `sourceReadAvailable=false` and rejects `read_binding_number` even for marked properties. The job expires after 30 minutes. Stopping it, closing the window or exiting the server ends access. The Inspector can stay loaded until the app exits. A reconnect within the same job keeps this mode and reports `reusedExistingHost`. Replace every target and element ID.

For a new debugging run, start with `Start-WpfDebugApp.ps1` or enable the SDK in a chosen window. Launch mode loads the inspector in the child process and offers only the main window. For .NET 10, use the complete framework-dependent WPF output, including its matching `.runtimeconfig.json`. If that file is missing or unreadable, rebuild the app. The launcher cannot start a .NET Framework 4.8 project under this inspector.

MCP approval settings belong to the host. DevTools does not show a second prompt. The SDK checks the server executable path. Both frameworks check the user SID, integrity SID and Windows session (Process.SessionId). Use the same interactive desktop. Separate logons within one Windows session are outside the tested isolation boundary. Other clients that can run that server as you can also read enabled windows.

When the task specifies a process or window, pass the known `processId`, `windowHandle` or both to `connect`. This also works with `framework="winui"`. These constraints only narrow the enabled candidates. If you get `TargetNotEnabled`, keep the original app running and stop. Do not drop the constraints or start another app. A .NET 10 WPF connection reports `wpf-sdk` for an explicit host or `wpf-launch` for the debug launcher. Rebuild the server and inspector together. For a self-contained .NET 8.0.34 x64 development app, choose [live selection, a debug launch or the isolated WPF SDK](reference/tools/index.md#inspect-a-net-8-wpf-app). Expect `wpf-attach-net8`, `wpf-launch-net8` or `wpf-sdk-net8`, respectively. Check the capabilities returned by `connect` before following the diagnostics below.

To list candidates without connecting, call `get_processes()` for WPF or `get_processes(framework="winui")`. Each row contains a process ID, window handle and executable file name. `architecture` describes the process. `runtimeModule` reports a single observed `coreclr.dll` or `clr.dll` module name. Either field can be null. A self-contained single file may embed the runtime. Use WPF `ping` after connecting to confirm the runtime version. Full paths and window titles are omitted. The list only covers advertised endpoints and does not guarantee access. Use the same optional `processId` and `windowHandle` filters as on `connect`. Check `truncated` before concluding that a window is missing.

If the session appears stalled, call `ping(targetId)`. A WPF reply (`wpf-dispatcher`) confirms a round trip to the selected window's Dispatcher and includes the target runtime and architecture. The WPF exchange times out after three seconds. A WinUI reply (`winui-surface`) confirms that the same visible DevTools surface and root are available. Only an SDK Dispatcher probe establishes UI thread responsiveness. `elapsedMs` includes transport overhead and any WinApp CLI startup. Successful probes preserve element IDs. After a timeout, reconnect to the original window and obtain new IDs.

Match each argument name in `tools/list` exactly, including case. Legacy arguments such as `windowFilter` and `selectionStrategy` return `UnknownArgument`. Identify the intended window before retrying with supported identifiers.

1. Call `connect()` for automatic discovery. A single window returns a `targetId`. If you receive `AmbiguousTarget`, match the known process ID and window handle and call `connect(choiceId)` within 60 seconds. If unsure, stop. No titles or executable paths are included.
2. Call `get_ui_summary(targetId)`. Use the button name and location to disambiguate. Each new summary invalidates the previous element IDs. A truncated result cannot establish absence.
3. Call `get_interaction_readiness(targetId, elementId)`. Inspect the effective state and the property source of each reported ancestor. A coerced child value alone cannot identify the cause. The command remains unevaluated. For a WinUI SDK with `buttonState`, select a built-in `Button` by `sdkName` instead of using the WPF summary. A `hitTestBlockedDepth` of 0 means the button's own flag is false; 1 means the first false flag is on its visual parent. Null means no false flag was observed through the app content root. An overlay can still cover an enabled button, so `pointerHit` stays `Unknown`.
4. Call `disconnect(targetId)` to end the connection. The SDK can still accept a new connection until the window closes or, with SDK integration, the developer cancels the listener. Connections expire after 30 minutes.

## Locate a repeated control

1. Call `get_visual_tree(targetId, pageSize=32)`. WPF starts at the window. WinApp starts at its connected surface. For a WinUI SDK with `visualSubtree`, first call `select_winui_field` with `sdkName` and include that `elementId` in the initial tree request. When both providers are present, omitting the root uses WinApp. SDK pages have `source="sdk"` and structural rows only. Protected inputs and nested lists stop traversal. Check `relation.skipped` before inferring absence. If an instance can no longer be verified, restart after `TreeUnavailable`. The root has `index=0` and `depth=0`. The default is 48 nodes per page, up to 64.
2. Use `parentIndex` to follow each candidate to its container. When `nextCursor` has a value, call `get_visual_tree(targetId, cursor=nextCursor)` with no other arguments. The cursor is single-use. Combine only pages with the same `snapshotId`. Start again on `TreeChanged` or `StaleCursor`.
3. To narrow the result, start a new query with an optional `elementId`, maximum `depth`, exact short type `filter` such as `Button`, or `compact=true` to omit names and child counts. Use the type shown by this tool. WinUI DevTools can label a template part more specifically than the app's managed projection. Filtering preserves preorder indices. A parent can be on another page or outside the filter. Keep the full result if you need to follow the path.
4. Use a non-null tree ID with `get_visual_count` or as a new tree root. For a visible WPF button you can also check `get_interaction_readiness`. Use a command summary for command metadata, a bound-text summary for WPF text, or `select_winui_field` for a static WinUI field.

A new tree replaces tree IDs and cursors. A new WPF summary or WinUI field selection also clears them. Password controls and their descendants have no names or IDs in this projection. No text values are returned. A null ID is only a structural entry. Recognized WinUI recycling branches also have null IDs. WinUI tree IDs describe visuals only. The same visual can display a different record without changing its handle. Never use a tree ID, name or position as evidence of a data record.

`visited` counts nodes within the requested depth before filtering. `matched` counts results across all pages. `scanned` includes the whole surface for WinApp and equals `visited` for SDK subtrees. `elapsedMs` covers the current request. `truncated` is true if there is another page or `depthLimited` is true or `skippedBranches` is positive. A depth cutoff requires a new query for more levels. Omitting depth allows all levels within the 12,000-node traversal and transport limits. A limit failure supplies no partial tree.

## Find a difference between WPF logical and visual parents

Use `get_logical_tree(targetId)` for content ownership. To inspect one part of a form, supply a current visual `elementId`. A TextBlock can own Run, Span or String entries. Items added directly to an ItemsControl can be logical children. Items supplied through ItemsSource can appear through generated visual containers without appearing as logical children. The result describes structure and types only. It contains no text or data values and issues no element IDs.

Set `compareVisual=true` to capture both trees in one Dispatcher operation. A ContentControl can own a TextBlock logically while a generated ContentPresenter is its visual parent. To check that case, find the TextBlock on the logical side, follow `relation.otherIndex` and compare the two `parentIndex` paths.

- `relation.side` identifies the logical or visual tree. Logical rows come first. Both roots start at depth 0. All indices refer to the combined snapshot, before filtering or pagination.
- `Both` pairs the same object. `LogicalOnly` and `VisualOnly` indicate no match on the other side. `Unknown` means that a depth cutoff, skipped branch or ambiguous identity prevents the comparison. A repeated name alone cannot establish a match.
- `relation.skipped` identifies protected input branches (`PasswordBox`, `TextBoxBase`) or custom child accessors. The tool omits their child counts. Check `skippedBranches`, `depthLimited` and `nextCursor` when `truncated` is true. If the path to a requested subtree passes through a protected branch or a custom visual child accessor, `TreeUnavailable` can occur before traversal. Retry from the window and check the skipped branches.

Use the same depth, filter, compact and page size options as for the visual tree. Both sides share the 12,000-row limit. To continue, pass **only** `targetId` and `cursor` to `get_logical_tree`. To follow a parent omitted by a type filter, repeat without the filter. Restart after `TreeChanged` or `StaleCursor`. Starting a new logical tree, visual tree or summary invalidates the logical cursor. The logical query preserves existing visual IDs.

## Check ownership in a WinUI 3 SDK subtree

Check for `logicalTree` in the SDK capabilities. Call `select_winui_field` with `sdkName` for a single loaded element, then pass its `elementId` to `get_logical_tree`. A selected list row cannot serve as the root. A WinApp visual ID cannot identify an SDK element. Only the SDK supplies these rows, including when both providers share the window.

The logical side follows panel children, a Border child, explicit local element content and inline collections on TextBlock and Span. The SDK checks the owner of each framework element. Use `compareVisual=true` to see a generated ContentPresenter between a Button and its content on the visual side. Match the rows by `relation.otherIndex`, even across pages. No text, item data or new IDs are returned.

The SDK skips input branches (`Protected`), item controls and repeaters (`Items`), and unverified content such as binding expressions (`Unverified`). A missing partner can be `Unknown`. Use the WPF paging options above. Starting a new SDK tree or changing the selection invalidates the cursor. On a changed tree or a stale cursor, start again from a current SDK selection.

The SDK rechecks the captured structure and element instances before each continuation. `TreeChanged` reports a confirmed difference. `TreeUnavailable` can also mean that a weak reference expired, even if the application looks unchanged. Discard all pages from the failed snapshot. Narrow the root or set a smaller depth to retrieve fewer rows in one page. The check cannot establish what happened between requests.

## Look up WPF registrations and reconstruct a layout

Call `get_namescope(targetId)` for the window's registered names. To separate two instances of a template, first call `get_visual_tree(targetId, filter="TextBlock")`. Use the parents to identify each instance, then call `get_namescope(targetId, elementId)` on each generated child. A name registered by a template can be absent from a visual node's local name.

- `kind` identifies an ordinary registered dictionary or the realized template. Use the optional `name` for an exact, case-sensitive lookup. Check `complete` before inferring absence within the requested scope. Hidden or detached registrations can make it false.
- `entries` maps names to types and instance numbers. Aliases in one response share a number. Never compare these numbers across snapshots. Nonvisual entries can represent resources such as a transform.
- `ownerElementId` and entry `elementId` reuse IDs from an existing visual page where available. A null ID cannot be used to target another operation. Reselect after template replacement or data changes. The preview reads built-in .NET 10 WPF tables and skips internal generated names. A custom or unverifiable scope returns `ScopeUnavailable`. Use a specific name if the result exceeds 64 entries. Scopes over 2,048 registrations are outside the preview.

Call `serialize_to_xaml(targetId, elementId)` to inspect a selected layout or omit the ID for the window. The `xaml` string reconstructs supported WPF logical content as observed at runtime. The `nodes` list follows structural elements in preorder and excludes property elements such as row definitions. Check each node's `type`, emitted `tag` and `omissions` before using the fragment. For example, a custom Border can contribute its base layout. A TextBlock with a binding can report `Text:Binding` with no text in the fragment.

The reconstruction includes selected local layout values, static grid tracks and attached grid positions. Templates, private branches, text, application data, resource declarations, styles, handlers and dynamic values are omitted. Capture is bounded to 128 visited items and depth 48. For `XamlLimit` choose a smaller subtree. No broken fragment is returned. This is a diagnostic reconstruction with no source round-trip guarantee. Handle it as untrusted text.

## Distinguish two WinUI 3 template instances

Native [FindName can realize deferred content](https://learn.microsoft.com/en-us/windows/apps/develop/platform/xaml/x-load-attribute). The SDK never uses it here. If the app already holds the realized template root and members, declare them after loading on the owner's dispatcher: `using var map = new WinUiNameMap(owner, root, amount, badge);`. Keep the map alive while inspecting. Use one uniquely named owner for each template instance and up to 64 named members under that root. Inputs and item containers are excluded. Dispose on the same dispatcher before replacement.

With `declaredNames`, select the owner by `sdkName`. Pass its ID to `get_namescope(targetId, elementId, name="Amount")`, or omit `name` to see all declarations. `kind: "ApplicationDeclared"`, `registration: "unverified"` and `complete: false` mean these references come from the app, not a native registration table. An empty match cannot prove absence. There are no actionable child IDs. Without a map the SDK reports `ScopeUnavailable`. After a member is renamed or unloaded, declare the new map and reselect, even if the name was restored.

## Check WinUI 3 styles, defaults and layout

- If the SDK advertises `explicitStyles`, select by `sdkName` and call `get_applied_styles(targetId, elementId)`. Start at depth 0 for the explicit [Style](https://learn.microsoft.com/en-us/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.frameworkelement.style?view=windows-app-sdk-1.8) and follow `BasedOn` for up to 32 layers. Compare `instance` only within a live connection while the same managed projections are alive. A different ID need not mean a native replacement. Each row counts direct setters, not their values or effects. `localState` describes the local slot (`Style`, `Null` or `Unset`). An empty chain does not exclude an implicit style. Theme, template and visual state sources stay unknown.
- With `templateBindings`, call `get_template_tree(targetId, elementId)` on the selected SDK control. Check `evidence`. For `TemplatedParentBinding`, follow `parentIndex` from `nodes[0]`. Each part has an existing binding on Width, Height, Opacity or Visibility whose [source object](https://learn.microsoft.com/en-us/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.data.bindingexpression.dataitem?view=windows-app-sdk-1.8) is the control itself. For `FrameworkTemplatePart`, the only node is the direct visual root, identical to the control's `ItemsView.ScrollView` or `ScrollView.ScrollPresenter` instance. This cannot establish ownership of an intervening Grid. Check `skippedBranches` for omitted branches. Names are observed. A matching name alone is insufficient. `TemplateUnavailable` does not mean there is no template.
- For a built-in WinUI 3 element selected by `sdkName`, check for `propertyMetadata`. Call `get_dp_metadata(targetId, elementId, propertyName="Width")` for the [type-specific default](https://learn.microsoft.com/en-us/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.dependencyproperty.getmetadata?view=windows-app-sdk-1.8), not the effective value. Supported: Width and Height (also Actual, Min and Max), HorizontalAlignment, VerticalAlignment, Opacity, Visibility, StackPanel.Orientation and Grid.Row, Column, RowSpan and ColumnSpan. Always qualify Grid properties. The SDK reports the identifier owner, not a registration history. The original registered owner and WPF-only flags are null. Custom targets and properties are unsupported. With `layoutBindings`, use `get_bindings` on the same properties except read-only ActualWidth and ActualHeight. For example, three equal widths can come from a literal, `x:Bind` and a live Binding. Only the last has an ordinary binding expression. `Unknown` does not prove a literal. With `layoutValues`, call `get_dp_value_source` on the same writable properties. Compare `value` with [`animationBase`](https://learn.microsoft.com/en-us/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.dependencyobject.getanimationbasevalue?view=windows-app-sdk-1.8). A bound width can remain at its base of 41.5 while the animated width is 81.5. Equal values do not exclude animation. `localState` describes the local slot and `bindingExpression` indicates a visible ordinary expression. The SDK reports `baseSource: "Unknown"` and never offers an edit.
- Check for `serializeToXaml` on the SDK provider. Select a unique loaded element using `select_winui_field(targetId, sdkName="SaveButton")`, then call `serialize_to_xaml(targetId, elementId)`. A WinApp ID, a recycled item or a window alone cannot identify this subtree. Without this SDK capability the tool returns `Unsupported`.

The result is a runtime observation (`source: "sdk"`, `projection: "runtimeReconstruction"`). Match the emitted XML elements in preorder to `nodes` by index and parent. The SDK follows verified content, not visual template wrappers. It can project Grid, StackPanel, Border, ContentControl, Button, CheckBox, RadioButton, ToggleButton, TextBlock and Image. Supported base shapes can stand in for custom types. Grid definitions, templates, input branches, text and unverified content are omitted. Check each node's `omissions`.

`observed` lists only the layout attributes emitted anywhere in the fragment, once each. A local Width, Height or StackPanel Orientation may appear, but its origin is unknown (`layoutSource: "unknown"`, `sourceXaml: "unavailable"`). For example, `Dynamic:Width` means an identified binding was omitted. An observed width of 41.5 does not rule out `x:Bind`. Never load this text as trusted markup. Reselect after replacement (`StaleElement`); choose a supported root for `XamlUnavailable` or a smaller subtree for `XamlLimit` (128 visited nodes, depth 48).

## Compare WPF button styles and templates

Select the button itself in `get_visual_tree`. To compare two buttons that look alike, run the following checks with each button’s `elementId`.

1. Call `get_applied_styles(targetId, elementId)`. Inspect `baseSource` and `isExpression` for the Style property. An implicit style can report `ImplicitStyleReference`. Explicit null can report `Local` with only a theme remaining.
2. Group the rows by `layer` (`Style` or `Theme`). Depth zero starts each chain. Higher depths follow BasedOn. Each row reports the target type, direct setter count and setter property names. Counts include event setters. Check `get_dp_value_source` for the winning layer of a particular property.
3. Call `get_template_tree(targetId, elementId)`. Read `state` first. The control can have no template (`NoTemplate`), a template without a root (`NotRealized`) or an instance (`Realized`). The tool never requests template application.
4. Each `parentIndex` indexes the current `nodes` array from zero. The walk follows only visuals with this same TemplatedParent. External content, nested templates, protected branches and custom child accessors contribute to `skippedBranches`. Names require verified template registration. `hasPartPrefix` marks the PART_ naming convention. It cannot establish a required part declaration. Only current visual IDs can be reused. Reselect after rebuilding a template.

The .NET 10 WPF style query allows 64 layers and 512 setters in total. ControlTemplate inspection allows 256 rows and 512 examined nodes. It excludes text input controls and custom visual access paths. `StyleLimit` or `TemplateLimit` returns no partial list. For WinUI 3, check the SDK capabilities `explicitStyles` and `templateBindings` separately. Neither is available with WinApp alone.

## Resolve WPF trigger conditions and setter effects

Call `get_triggers(targetId, elementId)` on a .NET 10 WPF element to inspect applied styles, theme, the control’s own ControlTemplate and element event declarations. Select the control that owns the template to inspect its trigger conditions.

- Start with `layer`, BasedOn `depth` and declaration `order` in that layer. Check the property, simple binding path, available scalar expectation, evidence and `match` under `conditions`. Multiple conditions must all match. One confirmed mismatch gives `Unmatched`. A missing condition expression can report `ExpressionNotCreated`. Inspection never requests a new binding. Custom objects are never compared. String values are withheld.
- Read `effect` on each setter. A matching trigger can report `Overridden` when a local Width wins. An unmatched one reports `Inactive`. Where a same-layer winner can be verified, `winnerIndex` points to the winning row in this response’s zero-based triggers array. Attribution requires a verified order and supported scalar declaration. A higher unresolved candidate, animation or expression can leave the effect `Unknown`. When a condition is unknown, a fallback style setter or default value cannot establish an override. A winning theme trigger has `layer` set to `Theme` and `baseSource` set to `DefaultStyleTrigger`.
- `Event` describes a declaration without event history. DataTemplate conditions are outside this query. More than 128 declarations, 512 combined conditions and setters, or an oversized response produce `TriggerLimit`. A named template part that is unrealized, protected or unverifiable can produce `TriggersUnavailable`.

## Which dictionary contains this resource key?

Call `get_resource_chain(targetId, elementId, resourceKey)` with one exact, case-sensitive string key of up to 256 UTF-16 code units. Empty strings and whitespace are distinct keys. Add `propertyName` such as `MinWidth` to check a local resource expression. For duplicate property names, include the registered owner. WinUI 3 dictionary traversal stays `Unsupported`: even `ContainsKey` or enumerating `Keys` constructed a [deferred resource](https://learn.microsoft.com/en-us/windows/apps/develop/performance/optimize-xaml-loading#optimize-resources-and-resource-dictionaries) in the test app. A matching value does not establish which key supplied it.

- **Limits.** .NET 10 WPF inspects up to 64 elements, 128 styles, 128 dictionaries and 16,384 entries. `ResourceLimit` never returns a partial result. Unverifiable window paths or unsupported storage can return `ResourcesUnavailable`.
- Read `chain` in lookup order. Each row describes one existing dictionary. `distance` counts framework parents from the selection. Application rows have no distance. Check the element, its style and BasedOn chain, template, theme style, then ancestors and application. Property-specific exclusions and inheritance boundaries apply. System resources are outside this search. Within a dictionary, check its own entries before merged dictionaries in reverse insertion order. `parentIndex` points to the enclosing row in this zero-based array. `mergedIndex` is the original collection index. Compare `dictionaryId` only within the current connection.
- On .NET 10 a `Skip…Now` boundary applies when search enters a parent. Starting on that element itself can still find its own and outer keys. `Skip…Next` checks that element before jumping. `SkipToApp` describes the jump even when there is no Application object.
- `firstMatchId` identifies the first dictionary containing the exact string key. A null result means no such key was seen within `boundary`. This search leaves resource values and deferred entries untouched. It cannot identify a prior resolution. For example, after disabling a theme, a fresh lookup returned 160 while the control still displayed 207. Compare with `get_dp_value_source`.
- `reference` can verify a local `DynamicResource`, report `DifferentKey` without revealing the other key, or remain `Unknown`. Omitting the property yields `NotRequested`. A literal and a resolved static resource can look identical. The original `declaration` stays unknown. Without an app report, `resolution` stays `Unknown` too.
- **WPF SDK history.** If your development app already receives [StaticResourceResolved](https://learn.microsoft.com/en-us/dotnet/api/system.windows.diagnostics.resourcedictionarydiagnostics.staticresourceresolved) while initializing a window, call `WpfInspectionHost.RecordStaticResource(this, e)` synchronously in that handler for non-sensitive events belonging to this window only. Use the matching SDK and server. Only built-in Button `Width` and `Height` on the window dispatcher before `Initialized` qualify. The SDK never enables global diagnostics, subscribes to events or replays a lookup.
- With `reportedStaticResources`, supply the property and exact key. When `resolution=ApplicationReported`, `reportedResolution.dictionaryId` identifies the dictionary the app reported. If the first lookup returned 140 and the button later acquires a nearer key worth 207, `firstMatchId` changes while the reported dictionary stays the same. The `sequence` and `reportedAtUnixMs` fields describe when the SDK received the report, not an independently verified resolution time. This does not prove the current provider. Duplicate reports for the same instance and property, a dictionary no longer in the chain or more than 128 reports per window leave the result unknown.

## Capture a WPF element

Check for `elementScreenshot` in the connection capabilities. When you need pixels, call `element_screenshot(targetId, elementId)` with a current visual tree or summary ID. All three WPF modes use the connected process and window. WinUI 3 currently returns `Unsupported`.

- Read the Base64 PNG from `data` in the MCP `image` block. The text and structured results contain metadata only. Check `pixelWidth`, `pixelHeight`, `dpiScaleX` and `dpiScaleY` for size and scale.
- `captureKind=elementOffscreen` uses the element's local coordinates and preserves supported rectangular clips on the element. It removes its on-screen offset and rotation. Occlusion by siblings or other windows is `unknown`. An image cannot prove which pixels were visible on the desktop.
- Visible text and images in children may appear in the PNG. The tool does not save the image. The host receives it and may retain it. Use development data suitable for that host.
- For `CaptureUnavailable`, choose a visible, laid-out child fully inside its ancestors' clips. Tested examples include simple buttons, text, frozen solid and gradient brushes and frozen in-memory CachedBitmap images. The inspector declines branches with password or text inputs, external visual brushes, unverified drawing resources, animations or masks.
- For `CaptureLimit`, select a smaller element. The limits are 4,096 pixels per side, 2,097,152 pixels total and 1 MiB of PNG data. Failures return no partial image.

## Locate the selected element

Check for `highlightElement` in the connection capabilities. Call `highlight_element(targetId, elementId)` to add a temporary black and white outline. It accepts neither keyboard focus nor pointer input. In WPF use a current visual tree or summary ID. In WinUI 3 use an SDK selection as described below.

- Set `duration` in whole milliseconds from 1 through 30,000. The default is 2,000. Removal runs on the app's UI thread and can be delayed while it is busy. `Added` confirms installation. A very short duration, clipping or occlusion can still keep it out of view.
- To clear early, call `highlight_element(targetId, elementId, duration=0)` with the same ID. `Cleared` confirms removal. `Inactive` leaves any outline on a different element untouched.
- Each session has one outline. In WPF, replacing it, requesting a new visual tree or summary, hiding or unloading the element, changing its data context or disconnecting removes it. On `StaleElement`, locate the intended row again. On `HighlightUnavailable`, check visibility, layout, the visual path and the adorner layer.

### WinUI 3 with the development SDK

1. After the window loads, call `WinUiInspectionHost.ListenAsync(window, serverPath, stopToken)`. No form or per-element registration is needed. Use matching builds. An older server may reject the newer SDK handshake.
2. Call `connect(framework="winui")` for the intended window. Look for `namedElements` and `highlightElement` on the SDK provider. WinApp alone and older SDKs without these capabilities return `Unsupported`.
3. Call `select_winui_field(targetId, sdkName="SaveButton")`. Use only `sdkName`. Take the exact name from the project. Pass its returned `elementId` to `highlight_element`. A WinApp tree ID, a validation selection or a state root cannot identify this element.

The SDK searches the loaded window content without expanding deferred content. Except for the realized row selections described below, it skips TextBox, PasswordBox, RichEditBox, NumberBox, AutoSuggestBox, ItemsControl and ItemsRepeater branches. Use a unique name within that scope, up to 128 letters, digits or underscores, starting with a letter or underscore. Duplicate matches return `AmbiguousElement`. The search stops at 12,000 nodes and checks up to 128 levels on the selected path.

Choose a visible element at least 8 by 8 DIPs with an empty composition child slot. An occupied slot returns `HighlightUnavailable`. If the app replaces the outline, clearing it preserves the app's new visual. The outline may appear in the app's own captures. Reselecting, hiding or unloading the element, changing its data context, disconnecting or stopping the listener clears the mark. The selection expires after two minutes even if you request another outline. Select again after a data change or `StaleElement`.

## Why can a control have a size and still be missing?

Select a node in `get_visual_tree` or a named WinUI SDK element and call `get_layout_info` with the same `targetId` and `elementId`. Check the `layoutInfo` capability first. Sizes use device-independent pixels (DIPs). The requested `desired` size can include margins. The framework reports `actual` and `render` sizes. The query never forces a layout pass.

### WPF

1. Check `pathValid` first. When false, sizes and positions are null. A `collapsedDistance` of 0 means the element itself is collapsed, 1 means its visual parent, and so on. If null, wait for the app to finish layout. The `isMeasureValid` and `isArrangeValid` flags refer to the selected element only.
2. Use `toWindow` with WPF matrix conventions to convert a local point to window DIPs. The axis-aligned `windowBounds` encloses the transformed render box. After rotation, `screenOriginPixels` can differ from its top left. This point is the element's origin in screen pixels. Read `dpiScaleX` and `dpiScaleY` separately.
3. Call `get_clipping_info`. Follow `distance` up the visual path to identify each clip. Compare `clientBounds`, each clip's enclosing bounds and the final `intersectionBounds`. The `area` uses square DIPs. An empty intersection has null bounds. The calculation approximates curves with polygons and intersects filled regions. It describes the part of the render box inside the clips. Check `isVisible` separately. Siblings, opacity, masks and actual painted pixels can still affect what you see.

Queries support up to 128 levels and 32 clips. Each flattened path is limited to 128 figures and 2,048 line endpoints. Supported clips include rectangles, ellipses, PathGeometry and StreamGeometry. Effects and unsupported paths return `LayoutUnavailable`. Oversized queries return `LayoutLimit`. For `LayoutCollapsed`, locate the collapsed visual. For `LayoutPending`, wait for layout.

### WinUI 3

For the WinUI SDK, check its own entry in `providers` for `layoutInfo` and `clippingInfo`. Use `select_winui_field(targetId, sdkName="SaveButton")` to get one ID for both tools. The two queries take separate snapshots. Check `source="sdk"` in each reply.

- `get_layout_info` returns reported sizes and the render box's four transformed `corners` in XamlRoot DIPs. The first corner is `rootOrigin`. For a rotated box it can differ from the top left of `rootBounds`. The content root has no `parentOrigin` within the selected path. Use `rasterizationScale` to convert DIPs to pixels. Layout validity remains unknown.
- `get_clipping_info` intersects the transformed box with the root extent and the XAML `Clip` rectangles along the visual path. A distance of 0 identifies the element. Each additional step moves one visual parent up. Check `ScrollContentPresenter` for a scroll viewport. The calculation uses the rotated corners before taking the final enclosing bounds. The area is in square DIPs.
- `empty=true` means the geometric intersection has zero area. Another control can cover the entire intersection, so occlusion stays unknown. This calculation excludes masks, implicit drawing constraints and composition-only clips. A path with 3D transforms, more than 32 clips or unsupported coordinates can return `GeometryUnavailable`. Select a loaded, visible element with a two-dimensional path.

For WinApp, use a tree ID or a selected static TextBlock. The `rootOrigin` and `parentOrigin` are relative to the root and parent respectively. Missing measurements are null. Collapsed controls can retain previous sizes and `layoutValidity` is `Unknown`. These fields cannot reconstruct rotated or scaled bounds or verify clipping. Registering an SDK visual state root alone does not provide these measurements.

## Count realized visuals in either framework

Use `get_visual_count(targetId)` and check `rootKind`. The default root is the WPF window (`wpf-window`) or the WinUI DevTools surface (`winui-surface`). WinUI can have additional visual ancestors above that surface. Those ancestors are outside the count. Supply an `elementId` from the latest tree, WPF summary or WinApp TextBlock selection to measure that subtree (`rootKind` is `element`). Select a resolved binding when using a WPF binding ID. If the element has changed, select it again. Never drop a failed element filter to get a window total.

The count includes the root, generated template parts and any collapsed descendants still present in the visual tree. Virtualized rows that have no visual contribute nothing. Each call samples the current tree. No labels, data values or individual nodes are returned.

WPF walks the selected tree on the Dispatcher. WinUI validates the whole DevTools surface before returning a count, including for a single field. The limit is 12,000 nodes in the traversed tree. `TreeLimit`, an incomplete tree or a WinApp output limit leaves the total unknown. On success, `rootIncluded` is true and `truncated` is false.

## Find a WPF binding or an unexpected property value

1. Choose the control in `get_visual_tree`. All three WPF connection modes support these reads. Start with `get_bindings(targetId, elementId, propertyName="Text")`. Check the returned owner to distinguish TextBox, TextBlock and ComboBox.
2. For a form, call `get_bindings(targetId, elementId, recursive=true)`. Without an ID the root is the window. Each `location` is a zero-based visual path from this root, with an empty string at the root. Use a fresh tree to resolve the path before acting. A new summary invalidates tree IDs.
3. Look at each property's `parts` in order. The first entry describes the outer expression. `parentIndex` links a child to its parent in that same array. A failed priority child can coexist with a working `activeChild`. Check `hasValidationError` separately from `status`. A snapshot cannot reconstruct past errors. `PathError` has several possible causes, including a null intermediate object.
4. Call `get_dp_value_source(targetId, elementId, propertyName="Width")` for the winning base source. Check `isAnimated`, `isExpression`, `isCoerced` and `isCurrent` independently. For example, a local width can mask a style trigger. After the app clears the local value, query the same control again to verify which source wins.
5. Call `get_dp_metadata` with the same arguments to check the default and flags for the actual derived control. A null flag means it was unavailable. The `owner` may be an alias added by `AddOwner`. The original type is `registeredOwner`.

Binding modes and update triggers describe the declaration. `Default` leaves the choice to WPF. `sourceKind` reports an explicit live source, element name or relative source when identifiable. `ImplicitOrUnknown` includes an explicit null source. Only simple member paths are shown. These queries omit input text, object values, converter parameters and validation messages. Value reads cover booleans, numbers and supported enums. Check `valueState` or `defaultState` for `Value`, `Null`, `NonFinite` or `Withheld`.

Check `unresolvedExpressions` before concluding that a property has no binding. WPF can keep two expressions marked Active after a trigger switch. On .NET 10 the inspector checks the stored expressions and the winning style layer without asking WPF to rerun the conditions. For example, a label may still show 125 after it switches from `Morning` to `Evening`. When the stored `Trigger` and `MultiTrigger` conditions and distinct ordinary binding declarations can all be verified, `get_bindings` uses the last matching setter in the most derived matching style. It checks that the corresponding expression is Active. It never compares displayed text. Custom comparisons, reused declarations and resource expressions can still leave the result unresolved. This extra check does not apply to updates or summaries. The count covers only the properties checked in this request. A `boundText` or `commands` summary with unresolved expressions sets `truncated=true`.

To locate a break in a path, pass both `elementId` and `propertyName` to `get_bindings` and leave `recursive=false`. Check each simple binding in `parts`. On a recognized .NET 10 layout, `resolutionState="Stored"` means the inspector could read the existing WPF path storage. The entries in `pathSegments` follow member order.

- `AccessorPresent` means WPF retained a source and an accessor. That member can still yield null or fail when evaluated.
- `Unresolved` means WPF reports a path error and the source is missing at this step. For a break at the second step of `Order.Customer.Amount`, check both the Order instance and the Customer member.
- `Unconfirmed` means this step is uncertain. This includes later steps where WPF may have retained an older accessor.

Read `usingFallback` together with `status`. A conversion failure may also use a fallback. An `Active` status alone cannot establish that an update occurred. A `resolutionState` of `Unavailable` means step evidence is unavailable, for example on an inactive priority branch or an asynchronous binding. Withheld paths and broad scans omit segment details. These fields cannot reconstruct the input of the last transfer.

On .NET 10, `coverage="wpf-registered"` checks registered properties on realized visuals. On `AmbiguousProperty`, omit the filter and use the returned `qualifiedProperty` for the binding, such as `Example.Meter.Rate`. If the full name is still ambiguous, the query fails. `UnsupportedProperty` means the name or its applicability could not be established. A numeric value can also be `Withheld` if reading it would load a deferred resource.

For `coverage="wpf-catalog"`, only the [compatibility catalog](reference/tools/index.md) is covered.

Both scans return `UnsupportedProperty` when no node can be confirmed to support the requested property. Check `checkedProperties`, `unresolvedExpressions` and `skippedBranches` before interpreting an empty array. Scans skip PasswordBox branches and read-only properties that cannot be bound. Limits are 2,048 nodes including skipped branch roots, 64 levels below the root, 1,048,576 property checks, 64 expression parts and a 128 KiB private message. On `BindingLimit`, narrow the subtree or specify a single property. On `StaleElement`, reacquire the intended instance.

Retry the same query on `PropertyRegistryBusy` or `PropertyRegistryChanged` when registration settles. `PropertyRegistryLimit` means the registry exceeds 16,384 entries.

## Which object supplies the WPF DataContext?

Select a field with `get_visual_tree`, then call `get_viewmodel(targetId, elementId)` in any WPF connection mode. Read `chain` from the selected element to its window. Each `parentKind` shows how to reach the next entry. The chain follows logical parents first. For a generated template child without a logical parent it follows the nearest visual framework element, often a ContentPresenter. For WinUI 3, use an SDK selection by `sdkName`. It reports references and local settings along the visual path. Inheritance stays unknown.

1. Look for `baseSource` changing from `Inherited` to `Local`. A local assignment can keep the same object or set it to null and block inheritance. Check `dataState`, `isExpression`, `isCurrent` and `isCoerced` together.
2. Compare `contextIndex` within this response. It points to the first zero-based entry holding that same object. Two rows can have the same `dataType` and different indices. A null context has no index. After recycling or `StaleElement`, select the element again.
3. For a binding on DataContext itself, inspect `sourceKind` and any simple `path`. Index keys are omitted. To see whether the field's **Text** binding uses its own source, call `get_bindings` for Text on the same element.

`properties` describes public, non-indexed CLR instance properties of the selected context. For a specific declaration, supply an exact, case-sensitive `propertyName` such as `Submit` (1–512 characters, nonblank). The filter runs before paging, with up to 64 entries per page. Check `propertiesTruncated`. Generic types use the definition name without type arguments. `publicGetter`, `publicSetter` and `commandType` describe declarations only. The tool does not read property values, call getters, check command availability or execute commands.

When present, pass `nextCursor` once as `cursor` with the same target, element and filter. Start again after a row change or a new first page. If an earlier inspector signals truncation without offering a cursor, filter by exact name. Compare object indices within one reply only.

### Read one model value explicitly

Use a known non-sensitive development field. Select a visible element in any WPF mode or use a WinUI SDK `sdkName` selection. Call `get_viewmodel(targetId, elementId, propertyName="Quantity")`. A unique, publicly readable Int32, Boolean or Decimal may offer a `readId`. Omitting the name never offers a value read.

Only when you intend to run app code, call `read_viewmodel_property(targetId, elementId, propertyName="Quantity", readId=...)`. The latest offer lasts at most 60 seconds and works once. The tool calls just the selected getter. Its `value` describes the getter's answer. It cannot establish the stored value or business version. Application code can change data or contact external services. `StaleRead` indicates an invalid selection or offer and `GetterFailed` indicates a getter failure. Following `ReadInterrupted`, a timeout or disconnection, code may have run. Never auto-retry.

`ContextUnavailable` indicates that a chain to the selected window could not be established. For `ViewModelLimit`, narrow the property filter or select a shallower element. Chains over 64 entries and oversized responses return no partial chain.

## Set or clear a WPF local value

1. Select a visible WPF element and call `get_dp_value_source`. Note `baseSource`, `value` and `propertyType`. Continue only if the result includes `changeId`. Use the same target, element and exact property name from the latest query. The ID is single use and expires after 60 seconds.
2. For example, change a local width of 125 with `set_dp_value(targetId, elementId, propertyName="Width", changeId=..., expectedValue=125, value=145)`. Query again and use the new ID with `clear_dp_value(targetId, elementId, propertyName="Width", changeId=..., expectedValue=145)`. If a style supplies 135, the immediate result shows `Style` and 135. Clearing an absent local value returns `NoLocalValue`.
3. Both operations can run application code and affect other elements. Check the rendered layout separately. Before restoring, query again and verify the current source and value. Set the old value only if it was local. Otherwise explicitly clear the override. The ID cannot prove that no intervening changes occurred. On `ChangeThrew`, `ChangedDuringEdit`, `ChangeInterrupted` or disconnection, the application may have changed. Never retry or restore automatically.

Supported properties cover width, height and their minimum and maximum (DIPs), horizontal and vertical alignment, `Grid.Row`, `Grid.Column`, both spans, `Panel.ZIndex`, `ClipToBounds`, `SnapsToDevicePixels` and `UseLayoutRounding`. Use `[left, top, right, bottom]` for a `Thickness` on `Margin` or the `Padding` and `BorderThickness` of a Border or Control. Supply four finite DIP values, for example `[1,2.75,5,6]`, for both the expected and replacement values. Only margins can be negative. A control can already have negative local padding. You can inspect it, but the tool cannot restore it, so it offers no local edit. Use JSON booleans and numbers, exact enum names and the strings `"NaN"` for automatic sizing and `"PositiveInfinity"` for an unbounded maximum. Bindings, resource expressions, animation, coercion, current-value overrides and unverified original values cannot be set or cleared directly. WinUI 3 does not support these edits.

## Override a WPF style on one element

1. Query the layout property with `get_dp_value_source`. Apply only when `styleAction="apply"`. This requires an explicit local style with one direct, effective constant setter for that property. Implicit styles, dynamic expressions, duplicate and masked setters do not offer apply.
2. To change a style width from 135 to 165, call `override_style_setter(targetId, elementId, propertyName="Width", changeId=..., expectedValue=135, action="apply", value=165)`. The selected element receives a new style with the original as `BasedOn`. The shared style remains intact. Triggers and local values can still take precedence. Style replacement can execute application code, recreate a template or affect descendants.
3. To restore, query that property again for `styleAction="restore"` and a fresh ID. Use `action="restore"`, pass the current effective `expectedValue` and omit `value`. The tool checks the element and variant identity before reinstating the original style reference. A local width of 152 set in the meantime still wins. Stop and reassess if the app replaces the style or the source cannot be verified. IDs have the same lifetime as local edits. Disconnecting does not restore the style automatically. When a binding or resource masks the setter, its readable effective scalar can still be used to restore the style. This ID cannot replace or clear the expression.

## Scroll to a selected element

Call `scroll_to_element(targetId, elementId)` on a connection advertising `scrollToElement`. Use a current WPF visual selection or a WinUI 3 SDK selection made with `sdkName`. This action can run application event handlers. It does not send desktop input.

- Choose a realized element that fits one ScrollViewer. For exactly two viewers, require `nestedScroll` on the WPF Inspector or WinUI 3 SDK and set `nested=true`. WinUI requires each viewer and its presenter to share the same visual content. The tool makes at most one request on the field (`BringIntoView` in WPF, `StartBringIntoView` in WinUI). Check offsets, units and transformed bounds in `before` and `after` for the inner viewport, and in `before.outer` and `after.outer` for the outer viewport. More than two viewers, explicit clips within the viewport and zoomed WinUI content are unsupported. On WinUI the SDK can scroll a uniquely named, realized ListViewItem or a direct ItemsRepeater item whose exact type is Border, Grid or StackPanel. These selections also support `get_visual_tree` with `visualSubtree`. Reselect a ListView row when the list reports a reset, a replacement at that index, or insertion or removal at or before it. This includes a reported move away and back with unchanged content. Older SDKs and unreported changes can miss this round trip. Selection checks the owner and index without searching the row template or assuming the inherited DataContext identifies a record. Reselect after a ListViewItem content change, a repeater index change (even if reversed), or recycling. Neither framework creates a container from a row number.
- `AlreadyVisible` sends no request. Otherwise the tool requests scrolling once. `Scrolled` requires an offset change and two consecutive stable observations with the full bounding box inside the viewport. Check `before` and `after`. Bounds and viewport sizes use DIPs. Check `offsetUnit` because WPF can use logical content units. This result does not establish desktop visibility, occlusion or the cause of movement.
- `ScrollUnavailable` indicates that the prerequisites could not be established. On `StaleElement`, reselect the intended item. If the application intercepts a request, the result can be `ScrollNotConfirmed`. On that result, `ScrollInterrupted`, cancellation or disconnection, check the application and row identity before deciding what to do. Movement may already have occurred. Never retry automatically.

## Request layout

Call `invalidate_layout(targetId, elementId)`. Omitting the element targets the connected WPF window. WinUI 3 needs an SDK offering `invalidateLayout` and an element selected by `sdkName`. The tool calls `InvalidateMeasure` once. After `Requested`, let the application perform normal layout and use `get_layout_info` on the original element. The framework can coalesce requests and the size can remain unchanged after measurement. On `LayoutInterrupted` or disconnection, verify the application first. Never auto-retry. A loaded WPF element with zero opacity can still receive the request.

## Watch a numeric or Boolean property

Use `watch_dp_changes` on one selected element with the `watchDpChanges` capability. In WPF use the current tree or summary ID. In WinUI 3 select a named SDK element with `sdkName`. Choose `Width`, `Height`, `MinWidth`, `MinHeight`, `MaxWidth`, `MaxHeight` or `Opacity`. Auto sizes appear as `"NaN"` and an unlimited maximum as `"Infinity"`. With `watchBooleanChanges`, you can also choose `IsEnabled` (WinUI requires a `Control`) or `IsHitTestVisible`. The initial and subsequent values are JSON booleans. Only transitions advance the sequence. Ancestors or occlusion may still prevent a hit. Use a matching Server and SDK for Boolean watches. A newer Server still supports numeric watches on older providers.

1. Call `watch_dp_changes(targetId, elementId, propertyName="Width")`. Keep the returned `subscriptionId` and `initial`. One effective-value subscription can be active per connected window session. If the size stays the same, also [watch for binding fallback](reference/tools/index.md#when-the-size-stays-the-same).
2. Reproduce the problem. Repeat the same target, element and property with `action="read"`, the subscription ID and `afterSequence=0`. For subsequent reads pass the previous `lastSequence`. Read does not consume changes. A future cursor is rejected.
3. Use `action="stop"` with the same arguments to retrieve the final batch and remove the observer. An expired or stale subscription has no readable history. Closing the session also removes the observer.

Each change gives its sequence, milliseconds since start and the effective value read in the framework callback. Repeated equal assignments can be silent, and reentrant changes may already be visible in a callback. Only the latest 64 entries are retained for up to 60 seconds from start. `missed` counts overwritten entries after your cursor. It cannot count writes that produced no callback. Changes of identity, visibility loss, unloading or replacing a selection can end observation early. In WPF a fresh tree or summary ends observation. For an STDIO client that handles custom notifications, replace `read` with `follow`. Listen for `notifications/wpf-devtools/changes` (or `notifications/wpf-devtools/visits` for a trace). The server reads the callback buffer immediately and ten more times 100 ms apart, plus processing time. It sends only nonempty batches before replying. Keep the connection free during the request. This neither stops nor extends the subscription. Check `notificationCount`, `lastSequence` and `missed` against the batches received. Order by subscription ID and sequence, not handler arrival. Read from your last confirmed cursor if a batch is missing. Cancelling a request can end the session.

## Investigate binding retention

Use `find_binding_leaks` when the selected control repeatedly receives a new binding on the same property. Check `bindingRetention` and select an element with a local WPF binding or a WinUI 3 SDK binding (`sdkName`). The source must be a reference type other than a string or password box. The monitor does not enumerate other controls or read source values.

1. Start with `targetId`, `elementId` and `propertyName` (`Width`, `Height` or `Opacity`). Optionally supply the connected `processId` and `threshold` (1–512 distinct sources, default 100). Keep the returned `observationId`.
2. Reproduce normal binding changes in the application. The monitor holds weak references and requests no collection. By default, keep the data context stable. A timer samples about every 50 ms while the UI thread is available and once on each read or stop. Fast changes may be missed even if `skipped` is zero.
3. Repeat the scope and threshold with the observation ID and `action="read"` or `action="stop"`. Only one observation may run at a time. Reading does not extend the 60-second lifetime. Reselecting or recycling the element ends a timer observation.
4. In WPF, stop the timer before calling `get_ui_summary` or starting a new `get_visual_tree` query. Either refresh clears it (`StaleObservation`). Continuing a page does not. To compare rows on the same control in either framework, look for `bindingRows` and include `sampleRows=true` on every call instead. This mode (`sampling="explicitRows"`) samples only on start, read and stop. After each data change, use a fresh ID for that same visual. In WPF, refresh the tree. In WinUI 3, reselect the same `sdkName` directly. This must resolve to the same managed instance. A different field, failed selection or change of provider ends the observation. Restart it even if you switch back. Generated list rows and repeater items are not eligible. A same-name replacement cannot join the observation. Only selected sources count, not every row shown between requests.

Within `evidence`, `distinct` counts observed source instances. Reusing the same instance counts once. `ended` excludes the current source. It is split into sources no longer reachable through the weak reference after a full collection opportunity (`collected`), those awaiting a full collection after the observed end (`pending`) and those still alive afterwards (`surviving`). `expressions` counts surviving sources with a live expression. `associated` requires a live definition that explicitly named the source. A source in an application cache alone does not qualify.

`potential` lists the observation-local source numbers in `candidates` when the associated count reaches the threshold. A later read may withdraw them. The result cannot identify a retaining root or prove a leak. `belowThreshold` covers only the observed sample. No ended relationships, pending collections, unreadable samples or exceeding 512 distinct sources yield `inconclusive`. Use a memory profiler to investigate why an object is still reachable.

## Sample UI rendering callbacks

On a connection with `renderStats`, call `get_render_stats(targetId)` once during a reproducible workload. The request attaches an observer for about one second and waits without blocking the UI. WPF uses `Rendering`. WinUI 3 needs its SDK and uses `Rendered`. Other windows on the same UI thread can affect this sample. The observer itself can change timing, especially when WPF is idle.

- Compare `sampleMs`, `callbacks` and `callbackHz` for comparable workloads. `intervalMs` measures gaps between callbacks with a monotonic clock. Only WinUI 3 supplies `frameDurationMs`, the duration reported by the framework, which can exclude application work.
- Each available distribution reports count, median, nearest-rank p95 and maximum. Only the most recent 512 callbacks are used for distributions. `dropped` counts earlier callbacks discarded from this buffer. It cannot count missed screen frames. A gap requires two observations. An idle sample with no callbacks has no frame duration.
- After detaching, the tool counts visual nodes rooted at the selected WPF window or WinUI 3 window content. Check `countError` if no total is available.

These measurements cannot determine GPU time, actual screen FPS or the cost of a specific element. Compare with an independent trace before attributing a slowdown.

## Trace one routed event

Select a visible element. WPF advertises `routedEvents` for registered events. WinUI 3 requires `traceRoutedEvents` and an SDK selection by name. Use `BringIntoViewRequested`, `Tapped`, `PreviewKeyDown`, `KeyDown`, `PreviewKeyUp` or `KeyUp` with the SDK. Only events whose original source is the exact selection qualify. A tap on a child in a button template can therefore be absent.

**Before refreshing the WPF tree or summary**, stop the trace and read its final batch. Starting a new `get_visual_tree` query (including a subtree) or calling `get_ui_summary` ends the trace and discards unread visits. The old `subscriptionId` returns `StaleSubscription`. Both queries also cancel any unused `dispatchId` (`StaleDispatch`). Select the element again and call `get_event_handlers` for a new ID. Continuing the same tree with a valid cursor does not reset these IDs.

1. Start `trace_routed_events(targetId, elementId, eventName)`. In WPF add the registering `ownerType` if necessary. Keep the `subscriptionId` and leave the selection in place.
2. Reproduce the action. Repeat the arguments with the subscription ID, `action="read"` and `afterSequence=0`. Use the previous `lastSequence` as the next cursor. Use `action="stop"` to read the final batch and detach.
3. Read `visits` in sequence. Each is one callback at a monitored node, including handled events. `distance` counts visual parent steps from the selection (zero). `handled` is the value at that point in dispatch. No event payload or key value is collected.

One trace runs for up to 60 seconds. The latest 64 visits are available. `missed` counts overwritten visits after your cursor. A route can cross a batch boundary. Visits do not identify individual dispatches or prove that a particular application handler ran. Only UI elements on the selected visual path are monitored. A direct event is monitored on the selection alone. Selection loss, expiry or disconnect can discard unread visits. For notifications use `action="follow"` as described under property watches.

**WinUI 3 registrations.** With `registeredHandlers`, select an `sdkName` and call `get_event_handlers` with `eventName="BringIntoViewRequested"` (or Tapped, KeyDown, KeyUp, PreviewKeyDown, PreviewKeyUp). The SDK reports only handlers the app attached through `WinUiRoutedHandler`, in registration order. For example, on the loaded element’s UI thread keep `new WinUiRoutedHandler(panel, "Tapped", "OpenDetails", new TappedEventHandler(OnTapped), handledEventsToo: true)` instead of attaching that handler separately. Give each handler a non-sensitive key unique within the element and event (ASCII letter, then letters, digits or underscores, 64 characters total). Up to 48 registrations per element. Dispose on the same thread; unloading detaches it. `scope="sdkRegistrations"` always has `complete=false`. An empty list can coexist with working app handlers. This query never invokes them or offers a `dispatchId`. For a WinApp connection with `eventDeclaration`, select a TextBlock by `name` and `automationId`. Use `get_event_handlers` with `eventName="BringIntoViewRequested"` and `declarationOnly=true`. `attribute=Present` or `Absent` refers to one verified, self-closing XAML tag, even if its attributes span several lines. A declared handler can be removed in code, and an undeclared one added. `currentRegistration` and `invocation` stay `Unknown`. Only a simple handler identifier can match. No handler name is returned. Unverified markup returns `SourceUnavailable`.
## Inspect WPF routed events
Use a connection advertising `routedEvents` and a visible WPF element. `get_event_handlers(targetId, elementId, eventName="Click")` looks up an already registered event. If more than one event has that name, specify the full registering `ownerType`, for example `System.Windows.Controls.Primitives.ButtonBase`. This query does not raise the event.

- Read `handlers` as registration metadata for this node. Check the registration source, class, declaring type, method and `handledEventsToo`. A registration can have several invocations. Identical registrations are preserved. Class, instance, style, control template and parent template registrations are separate. Ancestors, CLR events and code run inside a handler are outside this inventory.
- Check `complete` and `unavailable`. The .NET 10 reader depends on WPF internals. A layer can be unavailable, for example on a content presenter. If the registry is busy or inaccessible, an error is possible. Over 48 entries are refused. An empty partial inventory cannot establish absence. The list cannot predict which handlers will run.
- Only when explicitly requested, call `fire_routed_event` with the same arguments and the returned `dispatchId` within 60 seconds. Each lookup replaces the prior offer. A complete inventory for an event using the standard `RoutedEventHandler` can offer synthetic dispatch. Loaded, Unloaded and events requiring specialized arguments are excluded.
- The application receives one `RaiseEvent` with the selected element as source. This can run arbitrary application handlers and have irreversible effects. `Raised` reports that dispatch returned and includes the final `handled` flag. It does not simulate input or prove that a command ran. On interruption, inspect the outcome and never auto-retry.

WinUI 3 does not provide these operations in this build.

## Request one binding update

1. Start with a known non-sensitive development field. Use `get_bindings` with the exact `elementId` and `propertyName` and no recursion. A WPF `Width` query can offer a `toTargetId` or `toSourceId`, depending on the binding direction. For a WinUI SDK Slider selected via `sdkName`, query `Value`. Only an explicit TwoWay source update can be offered there. If the desired ID is absent, stop.
2. For example, use `force_binding_update(targetId, elementId, propertyName="Width", direction="toTarget", updateId=...)` with `toTargetId` to refresh from the source. To write back to the source, specify `direction="toSource"` and use `toSourceId`. Both IDs share one opportunity. Use the most recent query within 60 seconds. These actions run application code and can have external effects. A write uses the current pending value at execution time.
3. Check `invocation`, then verify the application independently. `Returned` confirms the call returned. A converter can decline a transfer without any validation error, and a notification can update other fields. Consequently `transfer` and `otherEffects` remain `Unknown`. WPF also reports current `bindingStatus` and `hasValidationError`. Later validation can still change the result.
4. `StaleUpdate` rejects an invalid or replaced observation. On `BindingUpdateError` (WPF returned with a binding error), `UpdateThrew`, `UpdateInterrupted`, timeout or disconnection the application may already have changed. Never replay, reverse direction or roll back automatically.

This operation requires a simple synchronous WPF binding on one current DataContext member or a supported WinUI SDK Slider binding with an explicit update trigger. A MultiBinding, a nested path, and generated `x:Bind` code have no update ID. The tool never refreshes an entire owner.

## Change a model property

Only request an intentional change to a known non-sensitive development field. Use a WPF visual selection or a WinUI SDK `sdkName` selection. First read that exact property with `read_viewmodel_property`. A response can offer a `writeId` for a public mutable Int32, Boolean or Decimal property on the same managed object. Without this ID, stop. A public setter declaration alone is insufficient.

For example, after reading 12, call `modify_viewmodel(targetId, elementId, propertyName="Quantity", writeId=..., expectedValue=12, value=45)`. Keep both values the same type as the observation. Use the ID once within 60 seconds. A fresh model query or active command invalidates the offer. The tool rechecks that field, calls the setter at most once, then reads the same field again if the selection remains current. Each step can have external effects.

Decimal uses `{"decimal":"12.30"}`. Copy the exact object into `expectedValue` and use the same format for the replacement. Keep the decimal point, trailing zeros and the sign of zero. Exponents, group separators, leading plus signs, redundant leading zeros, overflow and rounding are rejected. The check distinguishes `12.3` from `12.30`.

- `Matched` means the final getter returned the requested value. Verify the stored value, notifications and display independently. A model can silently change and revert between reads. `businessVersion` stays `Unknown`. This check gives no atomic update guarantee.
- `ValueChanged`, `GetterFailed`, `CheckInterrupted` or `StaleWrite` prevent a setter call. `InvalidModelValue` rejects mismatched types.
- `ReadbackDiffers`, `ReadbackFailed` or `ReadbackInterrupted` follow a setter that returned. `SetterThrew` can mean a partial change. On `WriteInterrupted`, timeout or disconnection the setter may already have run. Check the application. Never automatically repeat or undo the change.

## Why does the form still fail after clearing an error?

Call `get_validation_errors(targetId)` for the realized WPF window. For a single field, get a fresh ID from `get_visual_tree` and pass `elementId`. That query checks only the selected element. A form's BindingGroup can report an error on the form while the field has none. The tool works in all three WPF connection modes. For WinUI 3, use registered form validation instead.

- `errors` lists each entry that WPF has published in [Validation.Errors](https://learn.microsoft.com/en-us/dotnet/api/system.windows.controls.validation.geterrors?view=windowsdesktop-10.0), including multiple entries with the same rule. Check `location` from the query root, the rule type and `origin`. A matching expression gives you `qualifiedProperty`, a zero-based `partIndex` in the same order as `get_bindings`, and `bindingStatus`. A group or unknown origin gives no property attribution. Messages, exceptions and input values stay out of the reply.
- `bindingIssues` lists path and transfer failures, `AsyncRequestPending` and bindings with `isDirty=true` (a pending source update). Check `activeChild` on priority branches. A failed inactive branch can coexist with a working display. Use a fresh tree after a row change and recheck the binding before relying on an earlier position.
- `pendingValidation="Unobserved"` means the app may still be validating. An empty list describes the current sample only. The inspector never asks the model for errors or runs a rule. Query again after the app processes a notification.

For an intermittent failure, run `get_validation_errors(targetId, elementId, observe=true)` on one WPF visual while reproducing it. Check `samples` for a `PathError` even when `current` (the last snapshot) has no issues. Each of six reads reports `startMs`, `endMs`, coverage, `publishedErrorCount` and `bindingIssues`. The server waits 200 ms between reads. No tracing: gaps are unobserved and binding identity across reads is unverified. A stale selection or a snapshot over 8,192 UTF-16 code units stops the query without returning earlier samples. For `ValidationLimit`, retry without `observe`.

Check `coverage` and `unresolvedExpressions` for gaps in binding attribution. PasswordBox branches are skipped and counted in `skippedBranches`. Unrealized items and other windows are outside the scan. The node, depth, property and message limits above apply. Validation checks up to 16,384 expression parts in total, up to 64 per property, and returns at most 64 errors and 64 binding issues. On `ValidationLimit` no partial data is returned. Select a single field or retry after the error set shrinks. If the compatibility catalog has no applicable property on this node, `checkedProperties=0` still allows published errors. Their binding attribution is unknown and `bindingIssues` is empty.

## An enabled card does nothing

Use `get_ui_summary(targetId, kind="commands")` to find WPF ButtonBase controls with a direct command binding, including unnamed cards. Identify the intended control by its type and visual location. Locations are local to this summary. If several controls match and you cannot distinguish them, stop.

For these element IDs, `get_interaction_readiness` also reports the command binding status, a simple binding path when available, and whether a command is present. A card can be enabled while the binding reports `PathError` and `hasCommand=false`. Compare the data context assignment and the path in the app source. Neither the caption nor the command parameter is returned. This readiness check never calls `CanExecute` or `Execute`. Verify actual navigation independently.

### Check a command without a button

1. Check `connect` for `modelCommands` and `evaluateCommands`. In any WPF mode, pick a visible, loaded element with `get_visual_tree`. For WinUI 3 use an `sdkName` ID from the development SDK. Both inspect that element's current managed DataContext.
2. Call `get_commands(targetId, elementId)` to list public readable instance properties declared as ICommand or a compatible type. Inherited properties and custom command types count. Indexers, event handlers and properties declared as object do not. Use `commandName` for an exact match. Request 1 to 16 items per page. Pass `nextOffset` as `offset` with the same filters until it is null. `NotEvaluated` establishes only the declaration.
3. When you intend to check readiness, call `evaluate_commands(targetId, elementId, evaluationId, commandNames=["Save"])`. Use the latest page's single-use ID before requesting another page. Choose unique names from that page. The optional shared `parameter` defaults to null. It accepts a Boolean, a signed 32-bit integer or a string up to 256 UTF-16 units. With `decimalCommandParameter` in `connect`, pass `parameter={"decimal":"12.30"}` to preserve Decimal scale and the sign of zero. Only one exact field is allowed. Use a period for the decimal point, without exponents, rounding or extra leading zeros. A bare string stays a string. Older SDKs return `Unsupported` before calling the getter. Upgrade the server first: an older server can reject the newer SDK handshake. Keep sensitive data out of parameters.
4. **This runs application code on the UI thread and can change data or contact external services.** For each name in order it calls the getter once, then [CanExecute](https://learn.microsoft.com/en-us/dotnet/api/system.windows.input.icommand.canexecute?view=net-10.0) once if a command exists. It never calls Execute. `Allowed` and `Denied` apply to that argument at that moment. `Null`, `GetterFailed` and `CanExecuteFailed` distinguish a missing command from failures in either step. Raw exceptions are omitted. After `EvaluationInterrupted`, timeout or disconnection, some code may have run. Inspect the target and never retry automatically. WPF [RoutedCommand](https://learn.microsoft.com/en-us/dotnet/api/system.windows.input.routedcommand.canexecute?view=windowsdesktop-10.0) starts routing at the selected element, independent of keyboard focus. A button with an explicit CommandTarget may use a different route.

### Run one confirmed command

Use this only for an intended business action. Check for `executeCommand` in `connect`. On the selection above, call `get_commands(targetId, elementId, commandName="Save")`. Only an exact, unique declaration offers an `executionId`. Use either ID on the page once. A new query replaces the page. No earlier readiness check is required.

Call `execute_command(targetId, elementId, executionId, commandName="Save", parameter=12)`. The same parameter limits apply. The tool reads the getter once, checks the current instance and argument and calls [Execute](https://learn.microsoft.com/en-us/dotnet/api/system.windows.input.icommand.execute?view=net-10.0) once if allowed. WPF routing starts at the selected element. A [CommandBinding](https://github.com/dotnet/wpf/blob/main/src/Microsoft.DotNet.Wpf/src/PresentationCore/System/Windows/Input/Command/CommandBinding.cs) may recheck CanExecute while handling the event. This action does not simulate a button click.

- `effect=NotStarted` means the tool did not call Execute. The command may be null, denied or fail a check. A selection change during the check can yield `CheckInterrupted`. The getter and checks may still change data.
- `Returned` means the method returned. Verify actual navigation, data or notifications separately. Even a synchronous exception (`ExecuteThrew`) can follow a partial change.
- For `effect=Unknown`, `ExecutionInterrupted`, a timeout or a lost connection, inspect the app directly. Started code may keep running. Never retry automatically.

## Check the same field after a source change

For WPF, call `get_ui_summary(targetId, kind="boundText")`, then `get_binding(targetId, elementId)` on a named bound TextBlock. This replaces earlier button IDs. Reacquire IDs after a change of row. All three modes can return up to 256 characters of the current target text. Use a trusted development app with appropriate data.

`bindingStatus` and `bindingPath` describe the current simple binding. Compare a `PathError` with the source declaration. A null intermediate object can give the same symptom. The inspector does not walk the source or run the getter again. `visibleText` is a target value after layout checks, not pixel verification. Clipped, trimmed, inactive or unsupported fields can have a null result. Check `textState` before interpreting a blank.

`textState="UnresolvedSource"` means the inspector could not verify the source row. The result describes the binding on the control once, without returning its text or enabling a getter. Rows can change before the first read and still have the same broken path. Request a fresh summary before another check. Verify the data row separately.

An `Active` binding can still show stale text. Repeat the read after each independently driven action and check the displayed value against the expected state. A single observation cannot prove a change notification occurred.

### Optional source comparison

Only when the task calls for comparing a displayed value with its source, check `sourceReadAvailable` in the latest `get_binding` response. A development app must have marked that exact public `int` or `decimal` property with `[InspectableNumber]`. Use only fast, side-effect-free getters. Unmarked properties and arbitrary member paths are unavailable.

If available, `read_binding_number(targetId, elementId)` **executes application code on the UI thread**. Request it within one minute. One attempt consumes that element ID for source reads, even on a getter exception. Cancelling cannot undo a getter already running. Do not retry automatically. Basic binding reads still work.

## Check validation in a running WinUI 3 app

In a development build, reference `WpfDevTools.WinUI.dll` from the same build as the MCP server. The tested app is an unpackaged x64 .NET 10 app targeting Windows 10.0.26100.0 with Windows App SDK 1.8.260317003. Keep the SDK out of production. Your MCP host handles approval. The SDK checks the connecting process against the configured server executable, Windows user, session and integrity level. Anyone able to run that server under your account can access the enabled window.

On the UI thread after the window and both TextBoxes have loaded, call a method like this from your development code. Keep the form alive for the listener and pass it to the application's existing validation pipeline. `serverPath` is the absolute path of the server registered in the MCP host. Observe the returned task and cancel the token to stop.

```csharp
using var form = new WinUiValidation(window, ("Amount", amountBox), ("Total", totalBox));
var ticket = form.Begin();
// Example output from the app's own validator
form.Publish(ticket, new ValidationIssue(1, Rule.Range, IssueKind.Shared, "Amount", "Total"));
await WinUiInspectionHost.ListenAsync(window, serverPath, stopToken, form);
```

Import `WpfDevTools.WinUI`. Use 1–64 unique field identifiers of up to 64 ASCII letters, digits or underscores, starting with a letter. Keep them independent of user input and record IDs. Issue numbers are positive and unique within each batch. Use `Field` for one registered box, `Shared` for several and `Form` or `Unassigned` without keys. Rules are `Required`, `Range`, `Cross` and `Other`. No messages, input values or data objects are sent.

1. Start the app normally. Call `get_processes(framework="winui")` and `connect(framework="winui", processId=..., windowHandle=...)`. Check `providers` for SDK protocol 1 and `customValidation`. A listener without a form still supports the Dispatcher check and named element highlighting.
2. Call `get_validation_errors(targetId)` for the registered form. The `fields` in each issue are zero-based indices into `registered`. Count unregistered realized text boxes and skipped password branches separately using `unregistered` and `protectedBranches`. The SDK never runs validation or reads native validation messages.
3. For one box call `select_winui_field(targetId, validationKey="Amount")` and pass this `elementId` to `get_validation_errors`. Only issues affecting that box are included. Shared issues keep their kind with the selected box at index zero. A stale ID never widens the query to the entire form.
4. Interpret an empty list only with `state`. `Published` reports the most recent completed batch, `Pending` means the app started new work and `Unobserved` means no current result. More than 64 issues or a window scan over 12,000 nodes returns `ValidationLimit` without partial results.

Call `Begin`, `Publish` and `Cancel` on the UI thread. Every new ticket supersedes prior work. A late completion returns false. A data context change or unload invalidates the batch and selection. Call `Invalidate()` before switching records in place on the same objects. Routine updates of one record only require a new ticket. Recreate the form and listener for replacement controls. A shared publication revision cannot establish that two fields represent the same record.

The SDK watches the path that supplies each registered field's data. An inherited change can invalidate a ticket even when a parent handles the event and restores the old object immediately. Changing the local data source can also invalidate the selection even when the effective value looks identical. A stable local data context shields the field from unrelated changes above that source. After invalidation, reselect the field and check for a new publication. Disconnecting does not preserve obsolete results.

A single window has one entry even when it also uses the WinApp launcher below. `winui-sdk` needs no WinApp. `winui-headless` keeps its WinApp tools and can also include the SDK. `ping` checks the SDK Dispatcher (`winui-dispatcher` alone) and the original surface when present. In a combined session it reports `dispatcherElapsedMs` and `surfaceElapsedMs` separately. A newly added provider requires a new connection. If one provider disappears, reconnect and reselect. The two providers issue separate element IDs. Switching the selected field clears prior field and visual IDs. For an SDK selection, check for `visualSubtree` and supply its ID to `get_visual_tree`. Static field text reads still require WinApp. The launcher pins one visible WinApp surface and its root. A native input indicator can own a different handle, so use the window reported by the app or `Surface.list`. A second visible desktop XAML host interrupts the selection.

## Check visual states on a WinUI 3 root

The optional WinUI SDK can report visual states for a loaded layout root. Use the window, UI thread and server executable described above. Pass the actual element owning the groups, often a Grid, and one group your app already holds, for example to observe state changes. Avoid looking up names, accessing the first group by index or switching states just to register. Doing that could run markup extensions in a deferred template.

```csharp
using var roots = new WinUiVisualStates(window, ("Main", layoutGrid, choices));
await WinUiInspectionHost.ListenAsync(window, serverPath, stopToken, validation: null, visualStates: roots);
```

To share a listener with form validation, pass the form in the fourth argument. Use 1–64 distinct roots with fixed development identifiers following the same rules as the form. Keep your existing references alive. Call `roots.Invalidate()` before reusing the same objects for another record without a DataContext change. Stop listening before disposing the registration. During a selection the SDK tracks inherited changes on the selected path. If it changes, request a new root selection. Changes to another root do not by themselves invalidate the selected one.

1. Check for the SDK capability `visualStates` in `connect`. Call `select_winui_field(targetId, rootKey="Main")`, then `get_triggers(targetId, elementId)`. WinApp tree IDs and validation keys cannot identify a state root.
2. In each entry of `groups`, `current` is a zero-based index in that group's `states`, or null when no state is current. A state's `triggers` array reports built-in StateTrigger flags. Any active flag can enable that state. Other trigger types and names outside the identifier rules are returned as null. Programmatic state changes may have no triggers.
3. Two states can both produce a width of 132. Compare `setterCount` and `setterPaths` in declaration order, for example `["Width"]` versus `["Width", "Height"]`. Each path is an allowlisted layout property spelling, or null for an unrecognized declaration. An empty array means no setters. Null or missing fields mean the SDK provided no declaration data. The query does not resolve targets, read setter values, prove which setter won, inspect FrameworkElement event triggers or replay past transitions.

The SDK holds the selected groups for at most two minutes. Reads do not renew the selection. Reselect after a field switch, unload, data change, group replacement or expiry. Register a new root if the original root or the supplied group is gone. Missing capability returns `Unsupported`. Unverifiable states return `StatesUnavailable`. More than 16 groups, 128 states, 256 triggers or 256 setters across a root return `StateLimit`. Errors contain no partial lists.

## Find the source of WinUI 3 width and visibility

1. Connect with `connect(framework="winui")` and check for `dpValueSource`. Select a node with an ID from `get_visual_tree` or use the WinApp TextBlock ID from `select_winui_field`. Recycled containers and password fields do not provide reusable tree IDs.
2. Call `get_dp_value_source` with the same `targetId` and `elementId` and one property, `Width` or `Visibility`. The qualified forms `FrameworkElement.Width` and `UIElement.Visibility` also work.
3. Read `baseSource` for the winning layer reported by WinApp, such as `Style`, `Local` or `Default`. On a TextBlock, `Width` can report `baseSource="Binding"` when WinApp confirms an ordinary binding. The number is the current Width property, not the width of the text. A literal, a resource and `x:Bind` can all report `Local`. The result does not include a path or a resource key. If you do not need the number, check for `widthBinding` and call `get_bindings` for `Width` with the ID selected by `name` and `automationId`. `Unknown` does not mean unbound. With `bindingDeclaration`, repeat `get_bindings` with `declarationOnly=true` and `propertyName="Text"` or `"Width"`. WinApp must match the same kind of TextBlock declaration described below. An attribute like `{x:Bind Model.Price, Mode=OneWay}` yields `declaration=x:Bind` and `explicitMode=OneWay`. `Binding` and `Literal` are distinct. Use a simple dotted path with an optional explicit mode. Spaces after the comma are optional. Other markup or unverified source returns `SourceUnavailable`. An omitted mode stays `Unknown` because a parent can set `x:DefaultBindMode`. No value, path or markup is returned. A OneWay field can still miss a notification. `currentBinding` and `transfer` stay `Unknown`. With `widthDeclaration`, use the same selection and `get_resource_chain` with `propertyName="Width"` and `resourceKey="Meter"`. WinApp checks one self-closing TextBlock declaration against the built source, `x:Name` and `AutomationProperties.AutomationId`. The tag can span several lines if its line count matches the reported source range. The limit is 4,096 UTF-16 code units. It compares a simple ASCII key (letter or underscore first, then letters, digits, underscores, dots or hyphens; 256 characters maximum). `declaration` is `StaticResource`, `ThemeResource` or `DifferentKey`. A missing or unverified declaration returns `SourceUnavailable`. The server does not send the markup, resource name or file path to the host. A later write can leave a theme declaration unchanged while the value no longer follows the theme. `currentSource` is therefore `Unknown`, and `complete=false`. An unrecognized source returns `SourceUnavailable`. Clearing a local width can reveal a style with the same value. An explicit Auto width can report `valueState="Unset"`, `value=null` and `baseSource="Local"` together.

For a WinUI 3 Button selected in the WinApp tree, you can also request `Style` or `Template` (`FrameworkElement.Style` or `Control.Template`). Expect `valueState="SourceOnly"` and `value=null`. Use `baseSource` only for the requested property. An implicit style can supply Template while the Style property still reports Default. These fields cannot establish BasedOn, theme dictionary identity or ownership of template children.

For that button, `Height` or `FrameworkElement.Height` can report a local height. `Width` can report a finite value with source `Animation`. Two visual states can share both the value and the source. A theme resource can also report `Local`, which cannot establish the resource key or reference kind.

This query omits overridden layers and WPF animation, coercion and expression flags. Do not infer false from an absent flag. Reselect after a disconnect or a changed node.

## Check a WinUI 3 field

For [an existing WinApp window](reference/tools/index.md#inspect-a-running-winapp-window), use the separate visual diagnostics workflow. Use a trusted local, unpackaged C# Debug project built for Windows x64. Install the [official WinApp 0.9.0 x64 package](https://github.com/microsoft/WinAppCli/releases/tag/v0.9.0) or [official WinApp 0.8.0 x64 package](https://github.com/microsoft/WinAppCli/releases/tag/v0.8.0) in a trusted directory. Keep the package together. Build the project first. Run the [companion launcher](https://github.com/Evanlau1798/wpf-devtools-mcp#try-winui-3) alongside the registered server with PowerShell 7.4 or later. With `-Project` it starts a new headless DevTools session, never attaches to an existing process and keeps a temporary process record in the writable server directory. Stopping the launcher revokes discovery. The app and its Microsoft DevTools component stay loaded until the app exits. Keep `winapp.exe` and both DevTools DLLs from the same package. The `winapp` entry in `connect` → `providers` reports the CLI version. For an existing window, use the same package that enabled it.

Use a single visible window, a uniquely named static TextBlock and a unique, explicit AutomationId for the record. Use development data only. The direct parent and grandparent must be Grid, StackPanel, Border, RelativePanel or CommunityToolkit SwitchPresenter. Avoid recycled templates and controls that rebind in place. An element handle cannot identify an unannounced change to a business object.

1. Call `connect(framework="winui")`. When ambiguous, use the known window's choiceId with the same framework within 60 seconds. Never choose by display order.
2. Call `select_winui_field(targetId, name="CounterText", automationId="CounterDisplay")` for the [official sample](https://github.com/microsoft/WinAppCli/tree/v0.8.0/samples/winui-unpackaged-app). This verifies the structure by x:Name and checks the record key. Keep the returned elementId. The server checks the key again on reads.
3. Request `read_winui_field(targetId, elementId, field="text")` while the counter is on screen. Before a click, the sample shows `Count: 0`. If a field disappears, request `regionVisibility` (grandparent), `parentVisibility` or `visibility` (the field) individually. A collapsed ancestor can hide a locally visible child. Separate reads are observations at different times.
4. Call `disconnect(targetId)` before switching frameworks. Reconnect after restarting an app and select the new instance. Missing WinApp, invalid results, timeout or a changed window require checking the setup first. WPF runs independently.

To check binding evidence while the field is on screen, use `read_winui_field(targetId, elementId, field="textBinding")`. It returns `Binding` only when WinApp confirms an ordinary binding on Text. It returns `Unknown` for a plain value, which can include compiled `x:Bind` or literal text. The response omits the text. To read the current target string, request `text` separately. Neither read identifies the source path or proves a notification arrived.

For a development SDK window, look for `bindings` and `viewModel` in its `sdk` entry under `providers`. Use `select_winui_field(targetId, sdkName="AmountLabel")` to pick a unique, loaded TextBlock. Use the ID from that selection. With `bindingSubtree`, select a container by `sdkName` and call `get_bindings(targetId, elementId, propertyName="Text", recursive=true)`. The scan includes the root and realized visual descendants, including template parts. `visited` counts nodes including the input and item boundaries in `skippedBranches`. Those branches are excluded. `bindings` lists ordinary expressions. `unknown` counts applicable fields without an observed expression, including possible `x:Bind`. The zero-based preorder `index` applies only to this snapshot. There are no descendant IDs or updates. On `BindingLimit`, choose a smaller root (12,000 nodes, 64 expressions, 128 KiB SDK reply). Upgrade the server before the SDK. Older SDKs retain their single-field queries.

1. Call `get_bindings(targetId, elementId, propertyName="Text")`. For `kind=Binding`, inspect the mode, simple path, converter presence and source kind. `item=SameAsContext` means the current DataItem and the selected element's DataContext refer to the same object. Even a broken path can have a DataItem. For a simple DataContext path of up to 16 segments, check `clrPath.publicGetters` when available. For example, `[true,false]` for `Row.Amunt` means the first property has a public getter but the declared row type has no such public non-indexed getter for `Amunt`. The SDK starts with the actual model type and follows only sealed declared reference types, never getter results. A null entry is inconclusive. An absent report, dynamic members or missing notifications cannot establish a runtime error. Transfer stays `Unknown`. Without an ordinary expression, `kind=Unknown` can mean a literal or compiled binding.
2. For a DataContext binding to `Amount`, call `get_viewmodel(targetId, elementId, propertyName="Amount")`. Omit the filter to list up to 64 public instance property declarations per page, excluding indexers. This inspects only the selected element's current model. It returns no values and runs no getters, converters or commands.
3. Follow `chain` along the visual path to the SDK root. Compare `contextIndex` within this reply and check `local`. `Unset` means no local entry and `Null` means a local null. Two levels can share an object even if the lower level sets a local `Value`. This cannot establish logical inheritance, successful transfer or the owner of a compiled binding. Select again after data replacement or reloading.

To check which source currently supplies Visibility, request `visibilitySource`, `parentVisibilitySource` or `regionVisibilitySource` for the matching layer. The result contains only the winning source. For example, `Local` can mean an explicit Visible value overrides a style that sets Collapsed. It cannot tell you whether that style exists. The other recognized results are `Default` and `Style`. If the source is missing or unrecognized, `SourceUnavailable` leaves the field selected. You can still read the value.

The server uses the official experimental Surface.list and VisualTree.enumerate operations locally to identify a unique path. VisualTree.query processes the complete property chain of one selected element in memory per query. Reading text also checks the two containers, the record key, visibility and the on-screen accessibility element. Only the requested field is returned with its references. The server does not log the tree or property collection. A host can retain the requested result. A visible state alone does not prove that the field is unobscured.

### A field disappears after filtering

We reproduced two deliberately introduced faults on the home page of an isolated [WinUI Gallery copy](https://github.com/microsoft/WinUI-Gallery/tree/07ff476140efb9ed8de5e4778160b34d8bbf358f). The test used synthetic records on the existing `RecentlyVisitedTitle` TextBlock. The faults and record identifiers exist only in the test copy.

The field initially showed `125`. After the test app changed the view, we checked each container separately. A response for the immediate parent looked like this, with both IDs replaced by placeholders.

```json
{
  "success": true,
  "targetId": "<targetId>",
  "elementId": "<elementId>",
  "field": "parentVisibility",
  "value": "Collapsed"
}
```

| Test action | `parentVisibility` on RecentSamplesPanel | `regionVisibility` on RecentRegion |
| --- | --- | --- |
| Filter | Collapsed | Visible |
| Refresh | Visible | Collapsed |
| No history | Visible | Visible |

In the no-history case, the field itself correctly reported `Collapsed` and a text request returned `FieldNotVisible`. A value observed before a collapse says nothing about the hidden text.

We removed the two assignments that collapsed shared containers and kept the field's empty-state rule. After rebuilding and reconnecting, the old IDs failed. Both actions left the containers and the adjacent heading visible. Independent UI Automation checks confirmed `125` for EntryA, `219` for EntryB and a hidden field for no history.

### The field stays visible but the value stops changing

In a separate copy of the unpackaged sample, we bound a fixed TextBlock to a property that raised `PropertyChanged`. After the source changed from `125` to `219`, both MCP and UI Automation still read `125`. The XAML used `{x:Bind Data.Amount}`, which [defaults to OneTime](https://learn.microsoft.com/en-us/windows/apps/develop/data-binding/data-binding-in-depth). Changing just that expression to `{x:Bind Data.Amount, Mode=OneWay}` and rebuilding made both checks report `219` after the same update.

Use this change only for fields meant to follow updates. Verify the binding declaration and notification independently. The tool reads the displayed field and cannot establish the compiled binding mode or a source change.

## Verify the correction

A missing order total can have different causes. In WPF a binding path might contain a typo. In WinUI 3 an ancestor might have collapsed after the field was displayed. A blank region alone cannot distinguish these cases.

After a separately authorized source change and rebuild, select the new process. Check two distinct orders, a neighboring field and a field that should remain hidden. Confirm that the corrected value is visible on the intended row. A stale element reference or a successful build cannot establish that.

[Back to platform status](index.md)
