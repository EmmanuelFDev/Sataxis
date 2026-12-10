import type { Driver } from 'driver.js';
import { useEffect, useRef, type Dispatch, type RefObject, type SetStateAction } from 'react';

interface UseHorizontalNavigationTourOptions {
  enabled: boolean;
  storageKey?: string;
  ready: boolean;
  rootElementRef: RefObject<HTMLDivElement | null>;
  setScrollbarVisible: Dispatch<SetStateAction<boolean>>;
  setTourActive: Dispatch<SetStateAction<boolean>>;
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
    // La memoria de la sesión evita repeticiones si el almacenamiento no está disponible.
  }
}

function nextFrame(): Promise<void> {
  return new Promise(resolve => window.requestAnimationFrame(() => resolve()));
}

export function useHorizontalNavigationTour({
  enabled,
  storageKey,
  ready,
  rootElementRef,
  setScrollbarVisible,
  setTourActive,
}: UseHorizontalNavigationTourOptions): void {
  const confirmedReadyKeyRef = useRef<string | null>(null);
  if (enabled && storageKey && ready) {
    confirmedReadyKeyRef.current = storageKey;
  }
  const hasConfirmedReadiness = confirmedReadyKeyRef.current === storageKey;

  useEffect(() => {
    if (!enabled || !storageKey || !hasConfirmedReadiness || typeof window === 'undefined') return;

    // Este guard ocurre antes del import dinámico: un tour visto no monta Driver.js.
    if (hasSeenTour(storageKey) || activeTourKeys.has(storageKey)) return;

    let cancelled = false;
    let cleaningUp = false;
    let driverInstance: Driver | null = null;

    const startTimer = window.setTimeout(async () => {
      if (cancelled || hasSeenTour(storageKey) || activeTourKeys.has(storageKey)) return;

      const root = rootElementRef.current;
      const arrow = root?.querySelector<HTMLElement>(
        '[data-horizontal-navigation-tour-arrow="next"], [data-horizontal-navigation-tour-arrow="previous"]',
      );
      if (!root || !arrow) return;

      activeTourKeys.add(storageKey);
      setTourActive(true);
      setScrollbarVisible(true);

      try {
        const { driver } = await import('./horizontalNavigationTourDriver');
        await nextFrame();
        if (cancelled) return;

        const scrollbar = root.querySelector<HTMLElement>('[data-horizontal-navigation-tour-scrollbar]');
        const steps = [
          {
            element: arrow,
            popover: {
              title: 'Navegá entre columnas',
              description: 'Usá estas flechas para recorrer las columnas sin perder de vista el identificador ni el resultado.',
              side: 'bottom' as const,
              align: 'center' as const,
            },
          },
          ...(scrollbar ? [{
            element: scrollbar,
            popover: {
              title: 'Desplazamiento horizontal',
              description: 'También podés arrastrar la barra inferior. Aparece al acercar el puntero a la parte baja de la tabla.',
              side: 'top' as const,
              align: 'center' as const,
            },
          }] : []),
        ];

        driverInstance = driver({
          steps,
          duration: 150,
          showProgress: true,
          progressText: 'Paso {{current}} de {{total}}',
          nextBtnText: 'Siguiente',
          prevBtnText: 'Anterior',
          doneBtnText: 'Entendido',
          closeBtnLabel: 'Cerrar tutorial',
          showButtons: ['next', 'previous', 'close'],
          popoverClass: 'sataxis-horizontal-navigation-tour',
          overlayClickBehavior: 'close',
          scrollIntoView: false,
          stagePadding: 6,
          stageRadius: 8,
          onDestroyed: (_element, _step, { reason }) => {
            if (reason && USER_DISMISSAL_REASONS.has(reason)) {
              rememberTour(storageKey);
            }
            activeTourKeys.delete(storageKey);
            driverInstance = null;
            if (!cleaningUp) {
              setTourActive(false);
              setScrollbarVisible(false);
            }
          },
        });
        driverInstance.drive();
      } catch {
        activeTourKeys.delete(storageKey);
        if (!cancelled) {
          setTourActive(false);
          setScrollbarVisible(false);
        }
      }
    }, 250);

    return () => {
      cancelled = true;
      cleaningUp = true;
      window.clearTimeout(startTimer);
      driverInstance?.destroy();
      activeTourKeys.delete(storageKey);
    };
  }, [
    enabled,
    hasConfirmedReadiness,
    rootElementRef,
    setScrollbarVisible,
    setTourActive,
    storageKey,
  ]);
}
