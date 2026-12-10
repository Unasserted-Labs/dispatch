# Unasserted UI

Small, framework-level React primitives and neutral theme tokens for the Unasserted tools family. DISPATCH consumes this package from `src/Dispatch.Web` through a local `file:` dependency. The consumer's Vite build compiles its TypeScript source; a separate package build or registry is not required.

```tsx
import { Button, Badge, Field, Modal, EmptyState } from "@unasserted/ui";
import "@unasserted/ui/styles.css";
```

- `Button`: primary, secondary, ghost, and danger variants; defaults to `type="button"`.
- `Badge`: neutral, good, and warning status tones.
- `Field`: one input, select, or textarea with an explicit label and an optional description. Label text and help text remain separate for assistive technology.
- `Modal`: native dialog with focus containment, Escape support, backdrop dismissal, and focus restoration.
- `EmptyState`: an icon, short explanation, and a primary next action.
- `readTheme` / `applyTheme`: light, dark, and system modes; shared `unasserted.theme` browser preference.

Product behavior and domain types belong in the consuming application. The package has React peer dependencies and contains no DISPATCH API calls. Its colors and typography follow the neutral ATLAS design reference. This extraction does not modify ATLAS; it can adopt these primitives independently.
