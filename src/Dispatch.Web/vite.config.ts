import tailwindcss from "@tailwindcss/vite";
import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";

// Match ATLAS's service discovery pattern while preserving DISPATCH's strict loopback origin.
const apiUrl = new URL(process.env.DISPATCH_API_URL || process.env["services__dispatch-api__http__0"] || process.env.services__dispatch_api__http__0 || "http://127.0.0.1:5288");
if (apiUrl.hostname === "localhost") apiUrl.hostname = "127.0.0.1";
const target = apiUrl.origin;
export default defineConfig({
  plugins: [react(),tailwindcss()],
  resolve: { dedupe: ["react", "react-dom"] },
  server: {
    host: "127.0.0.1",
    port: Number(process.env.PORT || "5174"),
    strictPort: true,
    fs: { allow: ["../.."] },
    proxy: Object.fromEntries(
      ["/api", "/session", "/auth", "/health"].map((path) => [
        path,
        { target, changeOrigin: true },
      ]),
    ),
  },
  preview: { host: "127.0.0.1", port: 4174 },
});
