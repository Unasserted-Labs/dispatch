import { useEffect, useId, useRef, useState } from "react";
import type { CSSProperties, ReactNode } from "react";
import { GripVertical } from "lucide-react";

// ATLAS WorkspaceLayout.tsx, 0460382. The separator's pointer/keyboard contract is
// shared verbatim; left-side resizing is the same control with reversed direction.
function readNumber(key: string, fallback: number, min: number, max: number) {
  try {
    const value = Number(localStorage.getItem(key));
    if (Number.isFinite(value) && value >= min && value <= max) return value;
  } catch {
    /* Optional persistence. */
  }
  return fallback;
}
function save(key: string, value: string) {
  try {
    localStorage.setItem(key, value);
  } catch {
    /* Works without browser storage. */
  }
}
export function useWorkspaceLayout() {
  const [sidebarCollapsed, setSidebarCollapsed] = useState(() => {
    try {
      return (
        localStorage.getItem("dispatch.layout.sidebarCollapsed") === "true"
      );
    } catch {
      return false;
    }
  });
  const [preferredSidebarWidth, setSidebarWidth] = useState(() =>
    readNumber(
      "dispatch.layout.sidebarWidth",
      window.innerWidth >= 1600 ? 285 : window.innerWidth <= 1360 ? 248 : 270,
      220,
      440,
    ),
  );
  const [resizing, setResizing] = useState(false);
  const [viewportWidth, setViewportWidth] = useState(window.innerWidth);
  useEffect(() => {
    const resize = () => setViewportWidth(window.innerWidth);
    window.addEventListener("resize", resize);
    return () => window.removeEventListener("resize", resize);
  }, []);
  const maxSidebarWidth = Math.max(220, Math.min(440, viewportWidth - 388));
  const sidebarWidth = Math.min(preferredSidebarWidth, maxSidebarWidth);
  useEffect(
    () => save("dispatch.layout.sidebarCollapsed", String(sidebarCollapsed)),
    [sidebarCollapsed],
  );
  useEffect(
    () => save("dispatch.layout.sidebarWidth", String(preferredSidebarWidth)),
    [preferredSidebarWidth],
  );
  return {
    sidebarCollapsed,
    toggleSidebar: () => setSidebarCollapsed((value) => !value),
    sidebarWidth,
    maxSidebarWidth,
    resizeSidebar: (width: number) =>
      setSidebarWidth(
        Math.round(Math.max(220, Math.min(maxSidebarWidth, width))),
      ),
    resetSidebar: () =>
      setSidebarWidth(
        window.innerWidth >= 1600 ? 285 : window.innerWidth <= 1360 ? 248 : 270,
      ),
    resizing,
    setResizing,
  };
}
export function ResizeHandle({
  width,
  minWidth,
  maxWidth,
  onResize,
  onReset,
  onDragging,
  label,
  controls,
  side = "right",
  className = "",
}: {
  width: number;
  minWidth: number;
  maxWidth: number;
  onResize: (width: number) => void;
  onReset: () => void;
  onDragging: (value: boolean) => void;
  label: string;
  controls: string;
  side?: "left" | "right";
  className?: string;
}) {
  const helpId = useId();
  const drag = useRef<{
    pointerId: number;
    startX: number;
    width: number;
  } | null>(null);
  function finish() {
    if (!drag.current) return;
    drag.current = null;
    onDragging(false);
  }
  const direction = side === "left" ? 1 : -1;
  return (
    <div
      className={`chat-divider ${className}`}
      role="separator"
      aria-label={label}
      aria-orientation="vertical"
      aria-controls={controls}
      aria-valuemin={minWidth}
      aria-valuemax={maxWidth}
      aria-valuenow={width}
      aria-valuetext={`${width} pixels wide`}
      aria-describedby={helpId}
      tabIndex={0}
      title="Drag to resize. Double-click to reset."
      onPointerDown={(event) => {
        if (event.button !== 0) return;
        event.preventDefault();
        event.currentTarget.focus({ preventScroll: true });
        event.currentTarget.setPointerCapture(event.pointerId);
        drag.current = {
          pointerId: event.pointerId,
          startX: event.clientX,
          width,
        };
        onDragging(true);
      }}
      onPointerMove={(event) => {
        if (drag.current?.pointerId === event.pointerId)
          onResize(
            drag.current.width +
              direction * (event.clientX - drag.current.startX),
          );
      }}
      onPointerUp={finish}
      onPointerCancel={finish}
      onLostPointerCapture={finish}
      onDoubleClick={onReset}
      onKeyDown={(event) => {
        const step = event.shiftKey ? 50 : 20;
        if (event.key === "ArrowLeft") {
          event.preventDefault();
          onResize(width - direction * step);
        } else if (event.key === "ArrowRight") {
          event.preventDefault();
          onResize(width + direction * step);
        } else if (event.key === "Home") {
          event.preventDefault();
          onResize(minWidth);
        } else if (event.key === "End") {
          event.preventDefault();
          onResize(maxWidth);
        } else if (event.key === "Enter") {
          event.preventDefault();
          onReset();
        }
      }}
    >
      <span className="chat-divider-grip" aria-hidden="true">
        <GripVertical size={15} />
      </span>
      <span id={helpId} className="sr-only">
        Use Left and Right arrow keys to resize. Hold Shift for larger steps.
        Home minimizes, End maximizes, and Enter resets the width.
      </span>
    </div>
  );
}
export function ResizablePanels({
  id,
  left,
  right,
  defaultWidth = 400,
  minWidth = 280,
  label = "Resize contact list",
}: {
  id: string;
  left: ReactNode;
  right: ReactNode;
  defaultWidth?: number;
  minWidth?: number;
  label?: string;
}) {
  const key = `dispatch.layout.${id}.width`;
  const host = useRef<HTMLDivElement>(null);
  const [available, setAvailable] = useState(1200);
  const [preferredWidth, setPreferredWidth] = useState(() =>
    readNumber(key, defaultWidth, minWidth, 960),
  );
  const [resizing, setResizing] = useState(false);
  useEffect(() => {
    setPreferredWidth(readNumber(key, defaultWidth, minWidth, 960));
  }, [key, defaultWidth, minWidth]);
  useEffect(() => {
    if (!host.current) return;
    const observer = new ResizeObserver((entries) =>
      setAvailable(entries[0].contentRect.width),
    );
    observer.observe(host.current);
    return () => observer.disconnect();
  }, []);
  const maxWidth = Math.max(minWidth, Math.min(960, available - 388));
  const width = Math.round(
    Math.max(minWidth, Math.min(maxWidth, preferredWidth)),
  );
  const resize = (value: number) => {
    const next = Math.round(Math.max(minWidth, Math.min(maxWidth, value)));
    setPreferredWidth(next);
    save(key, String(next));
  };
  return (
    <div
      ref={host}
      className={`resizable-panels ${resizing ? "resizing-chat" : ""}`}
      style={{ "--list-width": `${width}px` } as CSSProperties}
    >
      <div className="resizable-list" id={`${id}-list`}>
        {left}
      </div>
      <ResizeHandle
        label={label}
        controls={`${id}-list`}
        side="left"
        width={width}
        minWidth={minWidth}
        maxWidth={maxWidth}
        onResize={resize}
        onReset={() => resize(defaultWidth)}
        onDragging={setResizing}
      />
      <div className="resizable-detail">{right}</div>
    </div>
  );
}
