# Working on WPF DevTools MCP

Use Traditional Chinese for conversations and English conventional commits. Do not use emoji. Keep user changes and local evidence intact.

## Scope

This checkout starts a new implementation. The legacy release contract, its 80 tools and its formal E2E gates apply to the archived line. A successful preview check never qualifies a release. No public binaries, tags, installers or production policy changes without approval.

- Diagnose before changing state. Keep the target, window, element instance and data scope explicit. Reject ambiguous or stale references.
- Access WPF objects on their owning Dispatcher. Basic diagnostics must avoid extra command evaluation, application getters, arbitrary formatting and tracing.
- Keep the WPF and WinUI 3 acceptance results independent. Use installed executables over real transports for product claims. A successful tool call also needs an independently observable result.
- Never require legacy files for the build. Keep local archives, experiments, plans, temporary logs and credentials out of Git. Only add ignore rules. Do not commit files under docs/. Public documentation belongs under docfx/.

## Development

Use separate worktrees for multi-step changes. Write a failing behavior test first, confirm why it fails, implement the smallest fix and recheck it. Build and test separately. Use real STA tests for Dispatcher-dependent behavior. Keep source and test files under 500 lines.

Check the affected scope before independent review. Preserve unresolved failures. Commit only accepted changes. Integrate reviewed work into master before any authorized push. Never push codex/* branches.

Build and validate both documentation languages with the commands in README.md. The documentation host is https://wpf-mcptools.evanlau1798.com/. Never substitute the installer alias.
