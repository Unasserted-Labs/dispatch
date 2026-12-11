import { Button, Modal } from "@unasserted/ui";
import { SettingsView } from "./Settings";
import type { OpenDialog } from "./types";

/** The same global settings dialog surface used by ATLAS, with outreach settings. */
export function GlobalSettings({
  open,
  onClose,
}: {
  open: OpenDialog;
  onClose: () => void;
}) {
  return (
    <Modal
      title="Settings"
      subtitle="Workspace preferences, model connections, and assistants."
      wide
      onClose={onClose}
    >
      <SettingsView open={open} />
      <footer className="modal-footer">
        <Button onClick={onClose}>Done</Button>
      </footer>
    </Modal>
  );
}
