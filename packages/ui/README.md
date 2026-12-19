# Local UI bindings

DISPATCH keeps small React bindings for ATLAS's shared controls here. This private, local package is consumed through a `file:` dependency and requires no registry or separate build. ATLAS remains the canonical implementation; it is not modified by this refactor.

```tsx
import { Button, Badge, Field, Modal, EmptyState } from "@unasserted/ui";
```

- `Button` binds ATLAS's primary, secondary, and subtle button classes, and defaults to `type="button"`.
- `Badge` uses ATLAS's outline-pill styling with explicit status text.
- `Field` connects a label and optional help text to its control.
- `Modal` extracts ATLAS's backdrop, panel, header, focus loop, Escape handling, dismissal, and focus restoration. Unique IDs and topmost-dialog handling support nested settings dialogs.
- `EmptyState` uses ATLAS's existing icon, heading, explanation, and action layout.

The canonical ATLAS CSS extracts are kept in `src/Dispatch.Web/src`, preserving their original cascade and declarations. `styles.css` here contains only adapters needed by DISPATCH's domain components. Theme handling lives in the web app's `theme.ts`, with an independent `dispatch.theme` preference and a system-theme listener.

See `docs/ui-parity.md` for source provenance and the intended boundary between shared UI and outreach behavior.
