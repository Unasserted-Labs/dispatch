import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import App from "./App";
import "./styles.css";
import "./neutral.css";
import "./layout.css";
import "./conversations.css";
import "./simplified-experience.css";
import "./agent-submissions.css";
import "./agent-connections.css";
import "@unasserted/ui/styles.css";
import "./dispatch.css";
import "./shell.css";
import "./workflow.css";
import "./outreach.css";
import "./minimal.css";
import { applyTheme, readTheme } from "./theme";

applyTheme(readTheme());
window
  .matchMedia("(prefers-color-scheme: dark)")
  .addEventListener("change", () => {
    if (readTheme() === "system") applyTheme("system");
  });
if (window.location.hostname === "localhost") {
  const canonical = new URL(window.location.href);
  canonical.hostname = "127.0.0.1";
  window.location.replace(canonical.href);
}
createRoot(document.getElementById("root")!).render(
  <StrictMode>
    <App />
  </StrictMode>,
);
