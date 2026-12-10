import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';
import { fileURLToPath } from 'node:url';

export default defineConfig({
  base: './', plugins: [react()],
  resolve: { alias: { '@': fileURLToPath(new URL('./src', import.meta.url)) } },
  build: { outDir: 'dist-certification-pdf', emptyOutDir: true,
    rollupOptions: { input: fileURLToPath(new URL('./certification-pdf.html', import.meta.url)) } },
});
