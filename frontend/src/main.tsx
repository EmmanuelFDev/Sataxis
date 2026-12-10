import React from 'react';
import ReactDOM from 'react-dom/client';
import { QueryClientProvider } from '@tanstack/react-query';
import { createBrowserRouter, RouterProvider } from 'react-router-dom';
import { AuthProvider } from './features/auth/AuthContext';
import { LanguageProvider } from './features/i18n/I18nContext';
import { App } from './app/App';
import { AppErrorBoundary, AppRouteErrorElement } from './app/AppErrorBoundary';
import { createSataxisQueryClient } from './shared/query/queryClient';
import { configureBrowserQueryFocus } from './shared/query/browserQueryFocus';
import { UnsavedChangesNavigationProvider } from './shared/hooks/UnsavedChangesNavigationProvider';
import { BrowserHistoryDirectionProvider } from './shared/hooks/BrowserHistoryDirectionProvider';
import '@fontsource-variable/inter';
import './app/styles.css';
import './app/tailwind.css';

configureBrowserQueryFocus();
const queryClient = createSataxisQueryClient();

function getBrowserRouterBaseName() {
  const baseHref = document.querySelector('base')?.getAttribute('href') ?? '/';
  try {
    const pathname = new URL(baseHref, window.location.origin).pathname.replace(/\/$/, '');
    return pathname === '' ? undefined : pathname;
  } catch {
    return undefined;
  }
}

const browserBaseName = getBrowserRouterBaseName();

if (browserBaseName && !window.location.pathname.startsWith(browserBaseName)) {
  const normalizedPath = window.location.pathname === '/' ? '/' : window.location.pathname;
  window.history.replaceState(
    null,
    '',
    `${browserBaseName}${normalizedPath}${window.location.search}${window.location.hash}`
  );
}
const router = createBrowserRouter([{ path: '*', element: (
  <BrowserHistoryDirectionProvider>
    <UnsavedChangesNavigationProvider>
      <LanguageProvider>
        <AuthProvider><App /></AuthProvider>
      </LanguageProvider>
    </UnsavedChangesNavigationProvider>
  </BrowserHistoryDirectionProvider>
), errorElement: <AppRouteErrorElement /> }], { basename: browserBaseName });

ReactDOM.createRoot(document.getElementById('root')!).render(
  <React.StrictMode>
    <AppErrorBoundary>
      <QueryClientProvider client={queryClient}>
        <RouterProvider router={router} />
      </QueryClientProvider>
    </AppErrorBoundary>
  </React.StrictMode>
);
