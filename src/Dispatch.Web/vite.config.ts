import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";

const target = process.env.DISPATCH_API_URL || "http://127.0.0.1:5288";
export default defineConfig({
  plugins: [react()],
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
