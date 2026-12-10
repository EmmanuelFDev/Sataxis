import type { Config, DriveStep, Driver } from 'driver.js';
import { useCallback, useRef, type RefObject } from 'react';
import { useFirstVisitTour } from '@/shared/ui/GuidedTour/useFirstVisitTour';

export type CertificationRunTourTab =
  | 'hierarchy'
  | 'nominal-results'
  | 'timeline'
  | 'summary'
  | 'evidence'
  | 'findings'
  | 'incidents'
  | 'accounts'
  | 'external-accesses';

interface UseCertificationRunGuidedTourOptions {
  enabled: boolean;
  ready: boolean;
  storageKey?: string;
  rootElementRef: RefObject<HTMLElement | null>;
  activeTab: CertificationRunTourTab | 'item';
  setActiveTab: (tab: CertificationRunTourTab | 'item') => void;
}

interface TourSnapshot {
  activeTab: CertificationRunTourTab | 'item';
  focusedElement: HTMLElement | null;
  windowScrollX: number;
  windowScrollY: number;
}

const selector = (name: string) => `[data-certification-tour="${name}"]`;
const certificationTabsSelector = '[role="tablist"][aria-label="Secciones del resultado de la certificación"]';
const certificationActionSelectors = [
  'button[aria-label="Verificar ejecución"]',
  'button[aria-label="Reintentar capturas y descubrimientos fallidos"]',
  'button[aria-label="Exportar PDF"]',
  'button[aria-label="Ir al trabajo del Worker"]',
] as const;

function resolveVisibleCertificationActionsAnchor(): HTMLElement | null {
  const visibleActions: HTMLElement[] = [];
  for (const actionSelector of certificationActionSelectors) {
    const actions = document.querySelectorAll<HTMLElement>(actionSelector);
    for (const action of actions) {
      const bounds = action.getBoundingClientRect();
      const styles = window.getComputedStyle(action);
      if (
        bounds.width > 0
        && bounds.height > 0
        && styles.display !== 'none'
        && styles.visibility !== 'hidden'
      ) {
        visibleActions.push(action);
      }
    }
  }
  const firstAction = visibleActions[0];
  if (!firstAction || visibleActions.length === 1) return firstAction ?? null;

  let commonAncestor = firstAction.parentElement;
  while (commonAncestor && !visibleActions.every(action => commonAncestor?.contains(action))) {
    commonAncestor = commonAncestor.parentElement;
  }
  if (!commonAncestor) return firstAction;

  const bounds = commonAncestor.getBoundingClientRect();
  return bounds.width > 0
    && bounds.height > 0
    && bounds.width < window.innerWidth * 0.75
    ? commonAncestor
    : firstAction;
}

function waitForElement(root: HTMLElement, targetSelector: string, timeoutMs = 2_000): Promise<HTMLElement | null> {
  const startedAt = performance.now();
  return new Promise(resolve => {
    const find = () => {
      const element = root.querySelector<HTMLElement>(targetSelector);
      if (element) {
        resolve(element);
        return;
      }
      if (performance.now() - startedAt >= timeoutMs) {
        resolve(null);
        return;
      }
      window.requestAnimationFrame(find);
    };
    find();
  });
}

async function changeTabAndMove({
  root,
  tab,
  targetSelector,
  setActiveTab,
  driver,
  direction,
}: {
  root: HTMLElement;
  tab: CertificationRunTourTab;
  targetSelector: string;
  setActiveTab: (tab: CertificationRunTourTab | 'item') => void;
  driver: Driver;
  direction: 'next' | 'previous';
}): Promise<void> {
  setActiveTab(tab);
  const target = await waitForElement(root, targetSelector);
  if (!target) {
    driver.destroy();
    return;
  }
  if (direction === 'next') driver.moveNext();
  else driver.movePrevious();
}

export function useCertificationRunGuidedTour({
  enabled,
  ready,
  storageKey,
  rootElementRef,
  activeTab,
  setActiveTab,
}: UseCertificationRunGuidedTourOptions): void {
  const activeTabRef = useRef(activeTab);
  activeTabRef.current = activeTab;
  const snapshotRef = useRef<TourSnapshot | null>(null);

  const prepare = useCallback(async () => {
    snapshotRef.current = {
      activeTab: activeTabRef.current,
      focusedElement: document.activeElement instanceof HTMLElement ? document.activeElement : null,
      windowScrollX: window.scrollX,
      windowScrollY: window.scrollY,
    };
    if (activeTabRef.current !== 'summary') setActiveTab('summary');
  }, [setActiveTab]);

  const restore = useCallback(() => {
    const snapshot = snapshotRef.current;
    snapshotRef.current = null;
    if (!snapshot) return;
    setActiveTab(snapshot.activeTab);
    window.requestAnimationFrame(() => window.requestAnimationFrame(() => {
      window.scrollTo(snapshot.windowScrollX, snapshot.windowScrollY);
      if (snapshot.focusedElement?.isConnected) snapshot.focusedElement.focus({ preventScroll: true });
    }));
  }, [setActiveTab]);

  const buildConfig = useCallback((root: HTMLElement): Config | null => {
    const context = root.querySelector<HTMLElement>(selector('context'));
    const indicators = root.querySelector<HTMLElement>(selector('indicators'));
    const outcome = root.querySelector<HTMLElement>(selector('outcome'));
    const coverage = root.querySelector<HTMLElement>(selector('coverage'));
    const tabs = root.querySelector<HTMLElement>(certificationTabsSelector);
    if (!context || !indicators || !tabs) return null;

    const steps: DriveStep[] = [
      {
        element: context,
        popover: {
          title: 'Contexto de la ejecución',
          description: 'Estás viendo el resultado histórico de esta ejecución. Sus datos y evidencias representan lo capturado en ese momento, no el estado actual del modelo.',
          side: 'bottom',
          align: 'start',
        },
      },
      {
        element: indicators,
        popover: {
          title: 'Indicadores principales',
          description: 'Conformes y desvíos resumen resultados comprobados. Cobertura indica cuánto pudo evaluarse; las incidencias señalan problemas que impidieron completar esa evaluación.',
          side: 'bottom',
          align: 'center',
        },
      },
      ...(outcome ? [{
        element: outcome,
        popover: {
          title: 'Resultado de Identidades y accesos',
          description: 'Estas distribuciones separan conformidad, desvíos y elementos no evaluables. Una misma Identidad puede reunir varios desvíos.',
          side: 'right' as const,
          align: 'start' as const,
        },
      }] : []),
      ...(coverage ? [{
        element: coverage,
        popover: {
          title: 'Cobertura y evidencia',
          description: 'Revisá la cobertura por plataforma y unidad. Una fuente parcial o no disponible reduce la certeza del resultado y no debe interpretarse como conformidad.',
          side: 'top' as const,
          align: 'center' as const,
        },
      }] : []),
      {
        element: tabs,
        popover: {
          title: 'Explorá el resultado',
          description: 'Resultados baja a cada Persona; Desvíos e Incidencias explican los problemas; Jerarquía aporta contexto y Evidencia conserva la trazabilidad de la ejecución.',
          side: 'bottom',
          align: 'center',
          onNextClick: (_element, _step, { driver }) => {
            void changeTabAndMove({
              root,
              tab: 'nominal-results',
              targetSelector: selector('nominal-results'),
              setActiveTab,
              driver,
              direction: 'next',
            });
          },
        },
      },
      {
        element: selector('nominal-results'),
        popover: {
          title: 'Resultados por Identidad',
          description: 'Filtrá la población y abrí una fila para revisar el detalle de la Persona, sus Cuentas, accesos y comentarios conservados por la certificación.',
          side: 'top',
          align: 'center',
          onPrevClick: (_element, _step, { driver }) => {
            void changeTabAndMove({
              root,
              tab: 'summary',
              targetSelector: certificationTabsSelector,
              setActiveTab,
              driver,
              direction: 'previous',
            });
          },
        },
      },
    ];

    steps.push({
      // DetailActions reproyecta su contenido al header. Resolver al entrar en el
      // paso permite encontrar la instancia visible aunque haya sido reemplazada.
      element: () => resolveVisibleCertificationActionsAnchor() ?? document.body,
      popover: {
        title: 'Acciones de la ejecución',
        description: 'Según tus permisos y el estado de la ejecución, desde aquí podés verificar, reintentar fuentes, exportar evidencia o ir al trabajo y a los desvíos asociados.',
        side: 'bottom',
        align: 'end',
        onPrevClick: (_element, _step, { driver }) => {
          const results = root.querySelector<HTMLElement>(selector('nominal-results'));
          if (results) driver.movePrevious();
          else {
            void changeTabAndMove({
              root,
              tab: 'nominal-results',
              targetSelector: selector('nominal-results'),
              setActiveTab,
              driver,
              direction: 'previous',
            });
          }
        },
      },
    });

    return {
      steps,
      scrollIntoView: true,
      allowKeyboardControl: true,
    };
  }, [setActiveTab]);

  useFirstVisitTour({
    enabled,
    storageKey,
    ready,
    rootElementRef,
    buildConfig,
    prepare,
    onStop: restore,
  });
}
