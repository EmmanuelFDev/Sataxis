import type { Config, Driver } from 'driver.js';
import { useEffect, useRef, type RefObject } from 'react';

export type FirstVisitTourStopReason = 'user' | 'cleanup' | 'error';

export interface UseFirstVisitTourOptions {
  enabled: boolean;
  storageKey?: string;
  ready: boolean;
  rootElementRef: RefObject<HTMLElement | null>;
  buildConfig: (root: HTMLElement) => Config | null;
  prepare?: () => void | Promise<void>;
  onStop?: (reason: FirstVisitTourStopReason) => void;
  startDelayMs?: number;
}

const activeTourKeys = new Set<string>();
const seenTourKeys = new Set<string>();
const USER_DISMISSAL_REASONS = new Set(['done', 'close', 'escape', 'overlay']);

function hasSeenTour(storageKey: string): boolean {
  if (seenTourKeys.has(storageKey)) return true;
  try {
    const wasSeen = window.localStorage.getItem(storageKey) === 'true';
    if (wasSeen) seenTourKeys.add(storageKey);
    return wasSeen;
  } catch {
    return false;
  }
}

function rememberTour(storageKey: string): void {
  seenTourKeys.add(storageKey);
  try {
    window.localStorage.setItem(storageKey, 'true');
  } catch {
    // La memoria de esta sesión evita repeticiones cuando el almacenamiento no está disponible.
  }
}

function nextFrame(): Promise<void> {
  return new Promise(resolve => window.requestAnimationFrame(() => resolve()));
}

export function useFirstVisitTour({
  enabled,
  storageKey,
  ready,
  rootElementRef,
  buildConfig,
  prepare,
  onStop,
  startDelayMs = 250,
}: UseFirstVisitTourOptions): void {
  const callbacksRef = useRef({ buildConfig, prepare, onStop });
  callbacksRef.current = { buildConfig, prepare, onStop };

  const confirmedReadyKeyRef = useRef<string | null>(null);
  if (enabled && storageKey && ready) confirmedReadyKeyRef.current = storageKey;
  const hasConfirmedReadiness = confirmedReadyKeyRef.current === storageKey;

  useEffect(() => {
    if (!enabled || !storageKey || !hasConfirmedReadiness || typeof window === 'undefined') return;
    if (hasSeenTour(storageKey) || activeTourKeys.has(storageKey)) return;

    let cancelled = false;
    let driverInstance: Driver | null = null;
    let stopped = false;

    const stop = (reason: FirstVisitTourStopReason) => {
      if (stopped) return;
      stopped = true;
      activeTourKeys.delete(storageKey);
      callbacksRef.current.onStop?.(reason);
    };

    const startTimer = window.setTimeout(async () => {
      if (cancelled || hasSeenTour(storageKey) || activeTourKeys.has(storageKey)) return;

      activeTourKeys.add(storageKey);
      try {
        await callbacksRef.current.prepare?.();
        await nextFrame();
        await nextFrame();
        if (cancelled) {
          stop('cleanup');
          return;
        }

        const root = rootElementRef.current;
        const config = root ? callbacksRef.current.buildConfig(root) : null;
        if (!root || !config || !config.steps?.length) {
          stop('error');
          return;
        }

        const { driver } = await import('./guidedTourDriver');
        if (cancelled) {
          stop('cleanup');
          return;
        }

        const originalOnDestroyed = config.onDestroyed;
        driverInstance = driver({
          duration: 150,
          showProgress: true,
          progressText: 'Paso {{current}} de {{total}}',
          nextBtnText: 'Siguiente',
          prevBtnText: 'Anterior',
          doneBtnText: 'Entendido',
          closeBtnLabel: 'Cerrar tutorial',
          showButtons: ['next', 'previous', 'close'],
          popoverClass: 'sataxis-guided-tour',
          overlayClickBehavior: 'close',
          stagePadding: 6,
          stageRadius: 8,
          ...config,
          onDestroyed: (...args) => {
            originalOnDestroyed?.(...args);
            const reason = args[2]?.reason;
            if (reason && USER_DISMISSAL_REASONS.has(reason)) {
              rememberTour(storageKey);
              stop('user');
            } else {
              stop(cancelled ? 'cleanup' : 'error');
            }
            driverInstance = null;
          },
        });
        driverInstance.drive();
      } catch {
        stop(cancelled ? 'cleanup' : 'error');
      }
    }, startDelayMs);

    return () => {
      cancelled = true;
      window.clearTimeout(startTimer);
      if (driverInstance) driverInstance.destroy();
      else stop('cleanup');
    };
  }, [enabled, hasConfirmedReadiness, rootElementRef, startDelayMs, storageKey]);
}
