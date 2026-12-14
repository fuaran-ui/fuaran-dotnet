import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";
import { resolve } from "path";
import { fileURLToPath } from "url";

const __dirname = fileURLToPath(new URL(".", import.meta.url));

// Port allocation: this sample's slot is declared in ./ports.json — Vite dev
// 24150–24159, preview 14150–14159 (a client-only Fable app, no SSR backend).
export default defineConfig({
  plugins: [react()],
  resolve: {
    // One React instance for the renderer and Fuaran.MVU.React (hooks break on
    // duplicates).
    alias: {
      react: resolve(__dirname, "node_modules/react"),
      "react-dom": resolve(__dirname, "node_modules/react-dom"),
    },
    dedupe: ["react", "react-dom"],
  },
  server: {
    port: 24150,
    strictPort: true,
    watch: {
      // Fable (run in a sibling terminal) emits the .js Vite watches.
      ignored: ["**/*.fs"],
    },
  },
  preview: {
    port: 14150,
    strictPort: true,
  },
});
