# ATLAS UI foundation in DISPATCH

ATLAS is the reference for shared shell behavior and controls. DISPATCH copies that foundation into its own repository and adapts the content and data bindings. This is a local extraction; there is no third UI repository, registry publishing process, or runtime dependency on ATLAS.

The reference is [research-atlas commit 0460382a20c2b6a2e87ef3a3d08426493a149227](https://github.com/Unasserted-Labs/research-atlas/tree/0460382a20c2b6a2e87ef3a3d08426493a149227/src/Atlas.Web/src), on `feature/simplified-research-experience` when the extraction was made. ATLAS source is unchanged.

## Source map

| Shared behavior | ATLAS source | DISPATCH implementation |
|---|---|---|
| App shell, sidebar, header, workspace chrome | `App.tsx` | `src/Dispatch.Web/src/App.tsx` |
| Workspace picker and manager | `Workspaces.tsx` | `src/Dispatch.Web/src/Workspaces.tsx` |
| Hierarchy, expansion, search, row actions | `Conversations.tsx` / `ConversationList` | `src/Dispatch.Web/src/WorkspaceFolders.tsx` |
| Pointer and keyboard separators | `WorkspaceLayout.tsx` | `src/Dispatch.Web/src/WorkspaceLayout.tsx` |
| Dialog focus, backdrop, header, footer | `Dialogs.tsx` | `packages/ui/src/index.tsx` / `Modal` |
| Theme preferences and application | `theme.ts` | `src/Dispatch.Web/src/theme.ts` |
| Settings categories, provider/account controls, theme picker | `GlobalSettings.tsx` | `src/Dispatch.Web/src/GlobalSettings.tsx` and `Settings.tsx` |
| Agent connection presentation | `AgentConnections.tsx`, `workflow.css` | `src/Dispatch.Web/src/AgentConnections.tsx` and `agent-connections.css` |
| Colors, type, spacing, fields, buttons, surfaces | `styles.css`, `neutral.css` | Same-named CSS plus local primitive wrappers |
| Chrome and responsive layout | `layout.css`, `conversations.css`, `simplified-experience.css` | Same-named extracted CSS files |

Common CSS declarations retain their canonical values; research/map-specific selectors are omitted. Domain adapters and DISPATCH-specific content styling live separately in `dispatch.css`, `shell.css`, and `workflow.css`. Buttons, fields, badges, empty states, and dialogs are reusable within DISPATCH through the existing private local `packages/ui` package. The package does not imply both applications currently import a single shared dependency.

## Behaviors

- The sidebar collapses and reopens, and its width is resizable with pointer or keyboard. Width and collapse state persist locally. Viewport clamping keeps the main content usable.
- Separators support Left/Right, Shift for larger steps, Home/End bounds, and Enter/double-click reset. Contact and conversation panes use the same control.
- Campaign folders support nesting, expand/collapse, search, rename, move, and context-menu actions. Moving or deleting a folder preserves campaigns and correspondence. Backend validation prevents folder cycles.
- The workspace manager creates, selects, and renames workspaces. Workspaces keep independent contact/campaign state.
- Settings uses the ATLAS modal/categories layout. ChatGPT and MCP controls retain DISPATCH's actual connection contracts and permissions.
- Light, dark, and system preferences apply immediately; system mode follows OS changes while the app is open.
- Modal focus is restored to its trigger; only the top modal handles Escape and focus trapping. Menus support arrow-key navigation and Escape.
- Narrow layouts use the navigation drawer and stack workflow panes. New styling does not require ATLAS to be running.

## Deliberate application differences

Branding says DISPATCH. Primary work is Inbox, Contacts, and Campaigns, with Settings in the shell. Campaign and contact data replace research conversations and nodes. Approvals appear beside the message and evidence; delivery appears in its campaign or conversation. These are domain differences inside the shared visual foundation.

Preferences use `dispatch.*` storage keys. API, Vite, dashboard, and telemetry ports remain separate from ATLAS. Its research database, authentication state, and code are never imported.

## Verification and future maintenance

`tests/Dispatch.Browser/e2e.mjs` exercises pointer/keyboard resizing, collapse persistence, workspace and folder controls, themes, campaign review, and the narrow layout against a real API with isolated data. CI publishes screenshots for review. `tests/aspire-smoke.py` starts DISPATCH while ATLAS's default ports are occupied.

For future shared UI changes, compare the mapped ATLAS source and update the DISPATCH extraction together. Do not invent new variants when an ATLAS control already serves the same purpose. A separately versioned shared package can be considered later if maintaining the two copies becomes a recurring problem.
