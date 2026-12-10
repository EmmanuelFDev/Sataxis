import { useEffect, useMemo, useRef, useState } from 'react';
import {
  buildCertificationHierarchyPage,
  type CertificationHierarchyTableRow,
} from '../adapters/certificationHierarchyRows';
import type { CertificationHierarchyEngine } from './useCertificationHierarchyEngine';

type HierarchyLoadWork =
  | { kind: 'expand'; key: string }
  | { kind: 'loadMore'; key: string };

interface PagedHierarchyLoaderOptions {
  enabled: boolean;
  engine: CertificationHierarchyEngine;
  rows: readonly CertificationHierarchyTableRow[];
  page: number;
  pageSize: number;
  paginationDepth: number;
  maxAutoExpandDepth: number;
}

interface HierarchyLoadPlan {
  work: HierarchyLoadWork[];
  waiting: boolean;
}

function appendNodeWork(
  plan: HierarchyLoadPlan,
  engine: CertificationHierarchyEngine,
  row: Extract<CertificationHierarchyTableRow, { kind: 'node' }>,
) {
  const { node } = row;
  if (!node.hasChildren || engine.getError(node.key)) return;

  if (engine.isLoading(node.key)) {
    plan.waiting = true;
    return;
  }

  if (!engine.isExpanded(node.key)) {
    plan.work.push({ kind: 'expand', key: node.key });
    return;
  }

  if (engine.getPagination(node.key)?.hasMore) {
    plan.work.push({ kind: 'loadMore', key: node.key });
  }
}

/**
 * Resuelve una página jerárquica completa sin depender del viewport.
 *
 * Primero materializa todas las unidades del nivel usado para paginar. Después
 * carga, en pasadas por nivel, la página elegida hasta maxAutoExpandDepth. El
 * consumidor mantiene un único overlay durante todas las pasadas, por lo que el
 * usuario nunca ve cómo la tabla crece mientras se arma la página.
 */
export function usePagedHierarchyLoader({
  enabled,
  engine,
  rows,
  page,
  pageSize,
  paginationDepth,
  maxAutoExpandDepth,
}: PagedHierarchyLoaderOptions) {
  const safePageSize = Math.max(1, Math.trunc(pageSize));
  const safePaginationDepth = Math.max(0, Math.trunc(paginationDepth));
  const safeMaxDepth = Math.max(0, Math.trunc(maxAutoExpandDepth));
  const requestKey = useMemo(
    () => [
      engine.runId,
      page,
      safePageSize,
      safePaginationDepth,
      safeMaxDepth,
      engine.isFallbackActive ? 'fallback' : 'remote',
    ].join(':'),
    [
      engine.isFallbackActive,
      engine.runId,
      page,
      safeMaxDepth,
      safePageSize,
      safePaginationDepth,
    ],
  );

  const [completedKey, setCompletedKey] = useState<string | null>(null);
  const [, requestRender] = useState(0);
  const activeRequestKeyRef = useRef(requestKey);
  const inFlightRef = useRef(new Set<string>());
  activeRequestKeyRef.current = requestKey;

  useEffect(() => {
    if (!enabled || completedKey === requestKey) return;
    if (engine.isRootLoading) return;

    const rootPagination = engine.getPagination('');
    const hasMaterializedRoot = rows.some(
      row => row.kind === 'node' && row.depth === 0,
    );

    // Al finalizar el request raíz existe un render intermedio posible donde
    // isRootLoading ya es false pero las filas normalizadas todavía no fueron
    // publicadas. No se debe considerar esa ventana vacía como página completa.
    if (
      !engine.rootError
      && (
        !rootPagination
        || (rootPagination.totalCount > 0 && !hasMaterializedRoot)
      )
    ) {
      return;
    }

    const plan: HierarchyLoadPlan = { work: [], waiting: false };

    // Para calcular páginas estables hay que conocer todas las unidades del
    // nivel de paginación. Esto incluye todas las páginas de la raíz.
    if (!engine.rootError) {
      if (engine.isLoading('')) {
        plan.waiting = true;
      } else if (engine.rootHasMore) {
        plan.work.push({ kind: 'loadMore', key: '' });
      }
    }

    for (const row of rows) {
      if (row.kind !== 'node' || row.depth >= safePaginationDepth) continue;
      appendNodeWork(plan, engine, row);
    }

    // Solo cuando la frontera de paginación está completa se conoce qué ramas
    // pertenecen a la página solicitada.
    if (plan.work.length === 0 && !plan.waiting) {
      const currentPage = buildCertificationHierarchyPage(
        rows,
        page,
        safePageSize,
        safePaginationDepth,
      );

      for (const row of currentPage.rows) {
        if (row.kind !== 'node' || row.depth >= safeMaxDepth) continue;
        appendNodeWork(plan, engine, row);
      }
    }

    const uniqueWork = Array.from(
      new Map(plan.work.map(item => [`${item.kind}:${item.key}`, item])).values(),
    );
    const availableWork = uniqueWork.filter(
      item => !inFlightRef.current.has(`${item.kind}:${item.key}`),
    );

    if (availableWork.length > 0) {
      for (const item of availableWork) {
        inFlightRef.current.add(`${item.kind}:${item.key}`);
      }

      void Promise.all(
        availableWork.map(item => item.kind === 'expand'
          ? engine.expand(item.key)
          : engine.loadMore(item.key)),
      ).finally(() => {
        for (const item of availableWork) {
          inFlightRef.current.delete(`${item.kind}:${item.key}`);
        }
        requestRender(current => current + 1);
      });
      return;
    }

    if (uniqueWork.length > 0 || plan.waiting || inFlightRef.current.size > 0) return;

    if (activeRequestKeyRef.current === requestKey) {
      setCompletedKey(requestKey);
    }
  }, [
    completedKey,
    enabled,
    engine,
    page,
    requestKey,
    rows,
    safeMaxDepth,
    safePageSize,
    safePaginationDepth,
  ]);

  return {
    isLoading: enabled && (engine.isRootLoading || completedKey !== requestKey),
  };
}
