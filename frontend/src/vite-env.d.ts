/// <reference types="vite/client" />

interface ImportMetaEnv {
  readonly VITE_PRODUCT_VERSION: string;
}

interface ImportMeta {
  readonly env: ImportMetaEnv;
}
