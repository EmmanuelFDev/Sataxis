import { useCallback, useEffect, useRef } from 'react';
import type { CertificationHierarchyEngine } from './useCertificationHierarchyEngine';

interface QueuedNode {
  key: string;
  depth: number;
  visualOrder: number;
  sequence: number;
}

interface VisibilityWaiter {
  parentDepth: number;
  sinceVersion: number;
  resolve: () => void;
  timer: ReturnType<typeof setTimeout>;
}

/**
 * Cola de expansión secuencial con prioridad de rama.
 *
 * Comportamiento:
 * - Los nodos visibles se encolan en vez de disparar la carga directamente.
 * - Se procesa una petición por vez.
 * - Si aparecen hijos durante una expansión, el nodo más profundo toma prioridad.
 *   De ese modo se completa la rama visual actual antes de pasar al hermano.
 * - Entre peticiones se espera un breve lapso para permitir que React monte los
 *   hijos y que sus IntersectionObserver los incorporen a la cola.
 *
 * El engine ya deduplica internamente: llamar expand() dos veces al mismo key
 * no genera dos requests.
 */
export function useSequentialExpansionQueue(
  engine: CertificationHierarchyEngine,
  {
    maxAutoExpandDepth = 2,
    levelDelayMs = 80,
  }: {
    maxAutoExpandDepth?: number;
    /** Conservado en el contrato para no romper consumidores; la cola es intencionalmente serial. */
    concurrencyPerLevel?: number;
    levelDelayMs?: number;
  } = {},
) {
  const pendingByKey = useRef<Map<string, QueuedNode>>(new Map());
  const visibleKeys = useRef<Set<string>>(new Set());
  const inFlight = useRef<Set<string>>(new Set());
  const processing = useRef(false);
  const scheduledProcess = useRef<ReturnType<typeof setTimeout> | null>(null);
  const disposed = useRef(false);
  const nextSequence = useRef(0);
  const engineRef = useRef(engine);
  const visibleEventVersion = useRef(0);
  const lastVisibleVersionByDepth = useRef<Map<number, number>>(new Map());
  const visibilityWaiters = useRef<Set<VisibilityWaiter>>(new Set());

  const notifyVisibleDepth = useCallback((depth: number) => {
    const version = ++visibleEventVersion.current;
    lastVisibleVersionByDepth.current.set(depth, version);

    for (const waiter of Array.from(visibilityWaiters.current)) {
      if (depth <= waiter.parentDepth || version <= waiter.sinceVersion) continue;
      clearTimeout(waiter.timer);
      visibilityWaiters.current.delete(waiter);
      waiter.resolve();
    }
  }, []);

  const waitForVisibleDescendant = useCallback(
    (parentDepth: number, sinceVersion: number) => {
      const descendantWasAlreadyObserved = Array.from(
        lastVisibleVersionByDepth.current.entries(),
      ).some(([depth, version]) => depth > parentDepth && version > sinceVersion);

      if (descendantWasAlreadyObserved || levelDelayMs <= 0) {
        return Promise.resolve();
      }

      return new Promise<void>(resolve => {
        let waiter: VisibilityWaiter;
        const finish = () => {
          visibilityWaiters.current.delete(waiter);
          resolve();
        };
        waiter = {
          parentDepth,
          sinceVersion,
          resolve: finish,
          timer: setTimeout(finish, levelDelayMs),
        };
        visibilityWaiters.current.add(waiter);
      });
    },
    [levelDelayMs],
  );
  engineRef.current = engine;

  const processQueue = useCallback(async () => {
    if (processing.current) return;
    processing.current = true;

    while (!disposed.current && pendingByKey.current.size > 0) {
      const next = Array.from(pendingByKey.current.values()).sort(
        (left, right) =>
          right.depth - left.depth
          || left.visualOrder - right.visualOrder
          || left.sequence - right.sequence,
      )[0];
      if (!next) break;

      pendingByKey.current.delete(next.key);
      const currentEngine = engineRef.current;

      // Una expansión anterior puede haber empujado esta fila fuera del
      // viewport. No ejecutar trabajo pendiente que el usuario ya no ve.
      if (!visibleKeys.current.has(next.key)) continue;
      if (inFlight.current.has(next.key)) continue;
      if (currentEngine.getChildren(next.key).length > 0) continue;
      if (currentEngine.isLoading(next.key)) continue;

      inFlight.current.add(next.key);
      const visibilityVersionBeforeExpand = visibleEventVersion.current;
      try {
        await currentEngine.expand(next.key);
      } finally {
        inFlight.current.delete(next.key);
      }

      // La señal del descendiente continúa inmediatamente; el timeout sólo
      // permite pasar a otro hermano cuando ningún hijo entra al viewport.
      if (!disposed.current) {
        await waitForVisibleDescendant(next.depth, visibilityVersionBeforeExpand);
      }
    }

    processing.current = false;
  }, [waitForVisibleDescendant]);

  const scheduleProcessQueue = useCallback(() => {
    if (processing.current || scheduledProcess.current !== null || disposed.current) return;

    // Agrupa los callbacks de IntersectionObserver del mismo ciclo. La primera
    // petición se elige después con el orden visual estable de las filas.
    scheduledProcess.current = setTimeout(() => {
      scheduledProcess.current = null;
      if (!disposed.current) void processQueue();
    }, 0);
  }, [processQueue]);

  useEffect(() => {
    disposed.current = false;
    return () => {
      disposed.current = true;
      if (scheduledProcess.current !== null) clearTimeout(scheduledProcess.current);
      scheduledProcess.current = null;
      pendingByKey.current.clear();
      visibleKeys.current.clear();
      for (const waiter of visibilityWaiters.current) clearTimeout(waiter.timer);
      visibilityWaiters.current.clear();
    };
  }, []);

  /**
   * Encola un nodo visible para expansión cuando entra al viewport.
   * Llamar esto desde el IntersectionObserver de cada NodeNameCell.
   */
  const setNodeVisibility = useCallback(
    (
      key: string,
      depth: number,
      visualOrder = Number.MAX_SAFE_INTEGER,
      isVisible: boolean,
    ) => {
      if (!isVisible) {
        visibleKeys.current.delete(key);
        pendingByKey.current.delete(key);
        return;
      }

      visibleKeys.current.add(key);
      notifyVisibleDepth(depth);

      if (depth >= maxAutoExpandDepth) return;

      // No encolar si ya está cargado, en vuelo o loading
      if (inFlight.current.has(key)) return;
      if (engineRef.current.getChildren(key).length > 0) return;
      if (engineRef.current.isLoading(key)) return;

      const existing = pendingByKey.current.get(key);
      pendingByKey.current.set(key, {
        key,
        depth,
        visualOrder: Math.min(existing?.visualOrder ?? visualOrder, visualOrder),
        sequence: existing?.sequence ?? nextSequence.current++,
      });

      scheduleProcessQueue();
    },
    [maxAutoExpandDepth, notifyVisibleDepth, scheduleProcessQueue],
  );

  return { setNodeVisibility };
}
