---
title: "17.2 The storefront's place"
description: "Chapter 17 of the Trax book, section 2: The storefront's place."
type: tutorial
area: general
parent: "17. A generated client"
grand_parent: The Trax book
nav_order: 2
snippet_context: none
follows: book/a-generated-client/how-it-fits-together
---

# 17.2 The storefront's place

The storefront is `web/`, beside the hub, a Vite and React project in TypeScript. Make the folder
by hand rather than with a template: create `web/` in the solution folder and write the five files
this page shows into it. The `src/` files come in the sections after it, and `npm install` in
17.5 fetches the packages `package.json` names.

```text
Shopfront/
├── Shopfront.Core/
├── Shopfront.Hub/
├── Shopfront.Worker/
├── machines/
├── tests/
└── web/
    ├── package.json
    ├── tsconfig.json
    ├── vite.config.ts
    ├── index.html
    └── src/
        ├── graphql/        the documents the page writes
        ├── trax/           what trax client generates; committed, never edited
        ├── connection.ts
        ├── main.tsx
        ├── App.tsx
        ├── Catalogue.tsx
        ├── OrderProgress.tsx
        └── MyOrders.tsx
```

```json file=web/package.json
{
  "name": "shopfront-web",
  "private": true,
  "version": "0.0.0",
  "type": "module",
  "scripts": {
    "dev": "vite",
    "build": "tsc && vite build"
  },
  "dependencies": {
    "@traxsharp/state-machine": "1.72.0",
    "graphql": "^16.10.0",
    "graphql-ws": "^6.0.0",
    "react": "^19.3.0",
    "react-dom": "^19.3.0"
  },
  "devDependencies": {
    "@types/react": "^19.3.0",
    "@types/react-dom": "^19.3.0",
    "@vitejs/plugin-react": "^6.1.2",
    "typescript": "~5.9.3",
    "vite": "^8.3.3"
  }
}
```

`@traxsharp/state-machine` is the runtime the generated client is built on. It is released from the
same repository as the NuGet packages, but not always at the same version: Shopfront pins 1.72.0,
which is ahead of the NuGet packages it uses. `graphql-ws` is the socket a subscription runs on.

```json file=web/tsconfig.json
{
  "compilerOptions": {
    "target": "ES2022",
    "lib": ["ES2022", "DOM", "DOM.Iterable"],
    "module": "ESNext",
    "moduleResolution": "bundler",
    "verbatimModuleSyntax": true,
    "resolveJsonModule": true,
    "allowImportingTsExtensions": true,
    "noEmit": true,
    "jsx": "react-jsx",
    "strict": true,
    "noUnusedLocals": true,
    "noUnusedParameters": true,
    "skipLibCheck": true,
    "paths": {
      "@traxsharp/state-machine": [
        "../../../../Trax.StateMachine/ts/src/index.ts",
        "./node_modules/@traxsharp/state-machine/dist/index.d.ts"
      ],
      "@traxsharp/state-machine/client": [
        "../../../../Trax.StateMachine/ts/src/client/index.ts",
        "./node_modules/@traxsharp/state-machine/dist/client/index.d.ts"
      ],
      "@traxsharp/state-machine/react": [
        "../../../../Trax.StateMachine/ts/src/react.ts",
        "./node_modules/@traxsharp/state-machine/dist/react.d.ts"
      ]
    }
  },
  "include": ["src"]
}
```

```ts file=web/vite.config.ts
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
```

The `paths` in `tsconfig.json` and the aliases in `vite.config.ts` only apply inside the Trax
repository, where the book's shop is built against the engine in the same commit. In a project of
your own the folder they name is not there, and both fall through to the package.

```html file=web/index.html
<!doctype html>
<html lang="en">
  <head>
    <meta charset="UTF-8" />
    <meta name="viewport" content="width=device-width, initial-scale=1.0" />
    <title>Shopfront</title>
  </head>
  <body>
    <div id="root"></div>
    <script type="module" src="/src/main.tsx"></script>
  </body>
</html>
```

```text file=web/.gitignore
node_modules
dist
```

## SDK Reference

> [Generated clients](/docs/statemachine/call-a-machine-from-typescript) | [trax client](/docs/reference/cli) | [Client manifest](/docs/sdk-reference/statemachine-api/client-manifest) | [Fetch only what a component needs](/docs/api/fetch-only-what-a-component-needs) | [Run progress](/docs/sdk-reference/graphql-api/run-progress)

---

Next: [17.3 The documents](/docs/book/a-generated-client/the-documents)
