import { Component, useEffect, useMemo, type ErrorInfo, type ReactNode } from 'react';
import { isRouteErrorResponse, useRouteError } from 'react-router-dom';
import { Button } from '@/components/ui/button';

interface AppErrorBoundaryProps {
  children: ReactNode;
}

interface AppErrorBoundaryState {
  hasError: boolean;
  moduleLoadError: boolean;
}

const MODULE_RELOAD_ATTEMPT_KEY = 'sataxis:module-reload-attempt';
const MODULE_RELOAD_COOLDOWN_MS = 60_000;

function isModuleLoadError(error: Error): boolean {
  return /failed to fetch dynamically imported module|importing a module script failed|error loading dynamically imported module|loading chunk .* failed/i.test(error.message);
}

function ErrorFallback({ moduleLoadError }: { moduleLoadError: boolean }) {
  return (
    <main role="alert" className="flex min-h-screen flex-col items-center justify-center gap-3 p-6 text-center">
      <h1 className="text-xl font-semibold text-primary-color">No se pudo mostrar esta pantalla</h1>
      <p className="max-w-md text-sm text-secondary-color">
        {moduleLoadError
          ? 'No se pudo cargar un archivo de esta versión. Recargá la pestaña para actualizarla.'
          : 'Ocurrió un error al cargarla. Recargá la pestaña para intentar de nuevo.'}
      </p>
      <Button type="button" onClick={() => window.location.reload()}>
        Recargar página
      </Button>
    </main>
  );
}

function normalizeRouteError(value: unknown): Error {
  if (value instanceof Error) return value;
  if (isRouteErrorResponse(value)) {
    return new Error(`${value.status} ${value.statusText}`.trim());
  }
  return new Error('Error desconocido al mostrar la ruta.');
}

export function AppRouteErrorElement() {
  const routeErrorValue = useRouteError();
  const routeError = useMemo(() => normalizeRouteError(routeErrorValue), [routeErrorValue]);
  const moduleLoadError = isModuleLoadError(routeError);

  useEffect(() => {
    console.error('No se pudo mostrar la ruta de SATAxis.', routeError);
    try {
      if (shouldReloadAfterModuleLoadError(routeError, window.sessionStorage, Date.now())) {
        window.location.reload();
      }
    } catch {
      // Si el almacenamiento no está disponible, se conserva la salida manual.
    }
  }, [routeError]);

  return <ErrorFallback moduleLoadError={moduleLoadError} />;
}

export function shouldReloadAfterModuleLoadError(error: Error, storage: Storage, now: number): boolean {
  if (!isModuleLoadError(error)) return false;

  const previousAttempt = storage.getItem(MODULE_RELOAD_ATTEMPT_KEY);
  if (previousAttempt !== null) {
    const elapsed = now - Number(previousAttempt);
    if (elapsed >= 0 && elapsed < MODULE_RELOAD_COOLDOWN_MS) return false;
  }

  storage.setItem(MODULE_RELOAD_ATTEMPT_KEY, String(now));
  return true;
}

export class AppErrorBoundary extends Component<AppErrorBoundaryProps, AppErrorBoundaryState> {
  state: AppErrorBoundaryState = { hasError: false, moduleLoadError: false };

  static getDerivedStateFromError(error: Error): AppErrorBoundaryState {
    return { hasError: true, moduleLoadError: isModuleLoadError(error) };
  }

  componentDidCatch(error: Error, info: ErrorInfo) {
    console.error('No se pudo mostrar la pantalla de SATAxis.', error, info);
    try {
      if (shouldReloadAfterModuleLoadError(error, window.sessionStorage, Date.now())) {
        window.location.reload();
      }
    } catch {
      // Si el almacenamiento no está disponible, se conserva la salida manual.
    }
  }

  render() {
    if (!this.state.hasError) return this.props.children;

    return <ErrorFallback moduleLoadError={this.state.moduleLoadError} />;
  }
}
