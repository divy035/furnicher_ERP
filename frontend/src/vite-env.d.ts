/// <reference types="vite/client" />

// The ONLY setting the app reads from the environment. It is public (it ends up in the browser code),
// so it must never hold a secret. See .env.example.
interface ImportMetaEnv {
  readonly VITE_API_BASE_URL?: string
}

interface ImportMeta {
  readonly env: ImportMetaEnv
}
