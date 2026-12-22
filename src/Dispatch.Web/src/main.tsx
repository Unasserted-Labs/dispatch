import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import App from "./App";
import "./styles.css";

if (location.hostname === "localhost") {
  const canonical = new URL(location.href);
  canonical.hostname = "127.0.0.1";
  location.replace(canonical.href);
} else {
  createRoot(document.getElementById("root")!).render(
    <StrictMode>
      <App />
    </StrictMode>,
  );
}
