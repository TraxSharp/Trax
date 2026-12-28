import { existsSync } from "node:fs";
import { fileURLToPath } from "node:url";
import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";

// In the Trax repository the client builds against the engine in the same commit, as the paths in
// tsconfig.json do for tsc; anywhere else that folder is not there and the package is used.
const engine = fileURLToPath(new URL("../../../../Trax.StateMachine/ts/src", import.meta.url));
const inRepository = existsSync(engine);

// The hub allows requests from http://localhost:5173 only, so the dev server never moves to another port.
export default defineConfig({
  plugins: [react()],
  resolve: inRepository
    ? {
        alias: [
          { find: /^@traxsharp\/state-machine\/client$/, replacement: `${engine}/client/index.ts` },
          { find: /^@traxsharp\/state-machine\/react$/, replacement: `${engine}/react.ts` },
          { find: /^@traxsharp\/state-machine$/, replacement: `${engine}/index.ts` },
        ],
        dedupe: ["react", "react-dom"],
      }
    : {},
  server: { port: 5173, strictPort: true, ...(inRepository ? { fs: { allow: [".", engine] } } : {}) },
});
