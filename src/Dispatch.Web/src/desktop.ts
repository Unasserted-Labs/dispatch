import { pairBrowser } from "./api";

declare global {
  interface Window {
    frameDesktop?: {
      readonly ready: boolean;
      call(command: "mounted" | "expand" | "close" | "focusTask" | "compact"): Promise<string | null>;
    };
  }
}

let mounted: Promise<string | null> | undefined;

// Called after React commits the authenticated mailbox. Reuse the existing
// pairing promise and send no account information through the native channel.
export function desktopMounted() {
  const frame = window.frameDesktop;
  if (!frame) return;
  return (mounted ??= pairBrowser().then(async () => {
    if (!frame.ready) {
      await new Promise<void>((resolve) =>
        window.addEventListener("frame-ready", () => resolve(), { once: true }),
      );
    }
    return frame.call("mounted");
  }));
}

export async function windowCommand(command: "expand" | "close" | "focusTask" | "compact") {
  const frame = window.frameDesktop;
  if (!frame) {
    if (command === "close") window.close();
    return;
  }

  // Wait for the mounted acknowledgment before changing the window.
  await desktopMounted();
  if ((await frame.call(command)) !== "ok")
    throw new Error("The desktop window did not respond. Try again.");
}
