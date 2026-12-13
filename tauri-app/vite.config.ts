import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";
import path from "node:path";

const localAppData = process.env.LOCALAPPDATA ?? process.env.TEMP ?? ".";
const cacheRoot = path.join(localAppData, "Winget-Updater-Build");

export default defineConfig({
  plugins: [react()],
  clearScreen: false,
  cacheDir: path.join(cacheRoot, "vite-cache"),
  build: {
    outDir: path.join(cacheRoot, "tauri-dist"),
    emptyOutDir: true,
  },
  server: {
    port: 1420,
    strictPort: true,
    watch: {
      ignored: ["**/src-tauri/**"],
    },
  },
});
