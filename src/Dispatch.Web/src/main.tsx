import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { applyTheme, readTheme } from "@unasserted/ui";
import App from "./App";
import "@unasserted/ui/styles.css";
import "./styles.css";

applyTheme(readTheme());
createRoot(document.getElementById("root")!).render(
  <StrictMode>
    <App />
  </StrictMode>,
);
