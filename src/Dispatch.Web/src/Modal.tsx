import { useEffect, useId, useRef, type ReactNode } from "react";
export function Modal({
  title,
  description,
  subtitle,
  children,
  onClose,
  wide = false,
}: {
  title: string;
  description?: string;
  subtitle?: string;
  children: ReactNode;
  onClose: () => void;
  wide?: boolean;
}) {
  const panel = useRef<HTMLDivElement>(null);
  // Child autoFocus runs during commit; remember the opener before that can move focus.
  const previousFocus = useRef(document.activeElement as HTMLElement | null);
  const closeRef = useRef(onClose);
  closeRef.current = onClose;
  const id = useId();
  useEffect(() => {
    const focusable = () =>
      Array.from(
        panel.current?.querySelectorAll<HTMLElement>(
          'button:not(:disabled),input:not(:disabled),select:not(:disabled),textarea:not(:disabled),a[href],[tabindex="0"]',
        ) || [],
      ).filter((item) => item.getClientRects().length > 0);
    const preferred =
      panel.current?.querySelector<HTMLElement>("[data-autofocus]");
    (preferred || focusable()[0] || panel.current)?.focus();
    const handleKey = (event: KeyboardEvent) => {
      // Only the topmost mounted dialog owns Escape and the focus loop.
      if (
        document
          .querySelectorAll("[data-dialog]")
          ?.item(document.querySelectorAll("[data-dialog]").length - 1) !==
        panel.current
      )
        return;
      if (event.key === "Escape") {
        event.preventDefault();
        closeRef.current();
      }
      if (event.key === "Tab") {
        const elements = focusable();
        if (!elements.length) {
          event.preventDefault();
          panel.current?.focus();
          return;
        }
        const first = elements[0],
          last = elements[elements.length - 1];
        if (
          event.shiftKey &&
          (document.activeElement === first ||
            !panel.current?.contains(document.activeElement))
        ) {
          event.preventDefault();
          last.focus();
        } else if (
          !event.shiftKey &&
          (document.activeElement === last ||
            !panel.current?.contains(document.activeElement))
        ) {
          event.preventDefault();
          first.focus();
        }
      }
    };
    document.addEventListener("keydown", handleKey);
    return () => {
      document.removeEventListener("keydown", handleKey);
      if (previousFocus.current?.isConnected) previousFocus.current.focus();
    };
  }, []);
  return (
    <div
      className="modal-backdrop"
      onMouseDown={(event) => {
        if (event.target === event.currentTarget) onClose();
      }}
    >
      <div
        className={`modal ${wide ? "wide" : ""}`}
        ref={panel}
        role="dialog"
        data-dialog
        aria-modal="true"
        aria-labelledby={id}
        tabIndex={-1}
      >
        <header>
          <div>
            <h2 id={id}>{title}</h2>
            {(subtitle || description) && <p>{subtitle || description}</p>}
          </div>
          <button
            className="icon-button"
            type="button"
            onClick={onClose}
            aria-label="Close dialog"
          >
            <svg
              width="20"
              height="20"
              viewBox="0 0 24 24"
              fill="none"
              stroke="currentColor"
              strokeWidth="2"
              strokeLinecap="round"
              aria-hidden="true"
            >
              <path d="M18 6 6 18M6 6l12 12" />
            </svg>
          </button>
        </header>
        {children}
      </div>
    </div>
  );
}
