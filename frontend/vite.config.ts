import { defineConfig, loadEnv } from 'vite';
import react from '@vitejs/plugin-react';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

import path from 'path';

const versionFile = fileURLToPath(new URL('../VERSION', import.meta.url));
const productVersion = (process.env.SATAXIS_PRODUCT_VERSION || readFileSync(versionFile, 'utf8')).trim();

if (!/^\d+\.\d+\.\d+$/.test(productVersion)) {
  throw new Error(`VERSION no contiene una versión válida: ${productVersion || '(vacío)'}`);
}

export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, process.cwd(), '');

  return {
    base: './',
    plugins: [react()],
    resolve: {
      alias: {
        '@': fileURLToPath(new URL('./src', import.meta.url)),
      },
    },
    define: {
      'import.meta.env.VITE_PRODUCT_VERSION': JSON.stringify(mode === 'development' ? productVersion : ''),
    },
    server: {
      port: 5173,
      proxy: {
        '/SATAxisApi': {
          target: env.VITE_API_PROXY_TARGET,
          changeOrigin: true,
          secure: false,
          ws: true,
          rewrite: path => path.replace(/^\/SATAxisApi/, ''),
        },
      },
    },
    build: {
      outDir: 'dist',
      assetsDir: 'assets',
      emptyOutDir: true,
      manifest: 'sataxis-assets-manifest.json',
      chunkSizeWarningLimit: 650,
      rollupOptions: {
        onwarn(warning, defaultHandler) {
          const code = (warning && warning.code) || '';
          const message = String((warning && warning.message) || '');
          if (code === 'INVALID_ANNOTATION' && message.includes('@microsoft/signalr')) return;
          defaultHandler(warning);
        },
        output: {
          // Los hashes son necesarios para invalidar la caché del navegador.
          // Se usan hashes hexadecimales y nombres lógicos legibles.
          hashCharacters: 'hex',
          entryFileNames: 'assets/sataxis-app-[hash:10].js',
          chunkFileNames: 'assets/sataxis-[name]-[hash:10].js',
          assetFileNames: 'assets/sataxis-[name]-[hash:10][extname]',
          manualChunks(id) {
            if (id.includes('node_modules')) {
              // Driver.js sólo se descarga cuando el onboarding de navegación realmente se inicia.
              if (id.includes('node_modules/driver.js')) return 'vendor-driver';
              if (id.includes('@microsoft/signalr')) return 'vendor-signalr';
              if (id.includes('@tanstack')) return 'vendor-query';
              if (id.includes('react-router-dom')) return 'vendor-router';
              if (id.includes('react')) return 'vendor-react';
              if (id.includes('lucide-react')) return 'vendor-icons';
              return 'vendor';
            }
            if (id.includes('/src/pages/DashboardPage')) return 'page-dashboard';
            if (id.includes('/src/pages/ConnectorsPage')) return 'page-connectors';
            if (id.includes('/src/pages/WorkerOperationsPage') || id.includes('/src/features/worker-operations')) return 'page-worker';
            if (id.includes('/src/pages/SystemSettingsPage')) return 'page-settings';
            if (id.includes('/src/pages/OrgTreePage')) return 'page-orgtree';
            if (id.includes('/src/pages/CertificationProcessPage') || id.includes('/src/pages/CampaignsPage')) return 'page-certification';
            return undefined;
          }
        }
      }
    }
  };
});
