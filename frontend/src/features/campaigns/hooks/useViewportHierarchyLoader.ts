import { useEffect, useRef } from 'react';
import type { CertificationHierarchyTableRow } from '../adapters/certificationHierarchyRows';
import type { CertificationHierarchyEngine } from './useCertificationHierarchyEngine';

export interface UseViewportHierarchyLoaderOptions {
  /** Filas actualmente en el área visible del scroll container. */
  visibleRows: CertificationHierarchyTableRow[];
  engine: CertificationHierarchyEngine;
  /**
   * Depth máximo hasta el que se auto-expanden los nodos visibles sin interacción del usuario.
   * Los nodos más profundos solo se cargan cuando el usuario los expande manualmente.
   * @default 2
   */
  maxAutoExpandDepth?: number;
}

/**
 * Hook de carga on-demand por viewport para la jerarquía de certificación.
 *
 * Comportamiento:
 * - Nodos visibles con depth < maxAutoExpandDepth → se auto-expanden y cargan sus hijos.
 * - Nodos visibles ya expandidos sin hijos cargados → se carga la siguiente página.
 * - Nodos de depth >= maxAutoExpandDepth → solo cargan si el usuario los expande.
 *
 * Esto evita que el engine pre-cargue toda la jerarquía al montar.
 */
export function useViewportHierarchyLoader({
  visibleRows,
  engine,
  maxAutoExpandDepth = 2,
}: UseViewportHierarchyLoaderOptions) {
  const scheduledRef = useRef<Set<string>>(new Set());

  useEffect(() => {
    for (const row of visibleRows) {
      if (row.kind !== 'node') continue;

      const node = row.node;
      if (!node.hasChildren) continue;

      const alreadyLoading = engine.isLoading(node.key);
      const alreadyScheduled = scheduledRef.current.has(node.key);
      if (alreadyLoading || alreadyScheduled) continue;

      const isExpanded = engine.isExpanded(node.key);
      const children = engine.getChildren(node.key);
      const alreadyLoaded = children.length > 0;

      if (isExpanded && !alreadyLoaded) {
        // Nodo expandido sin hijos cargados → cargar hijos
        scheduledRef.current.add(node.key);
        void engine.expand(node.key).finally(() => {
          scheduledRef.current.delete(node.key);
        });
      } else if (!isExpanded && node.depth < maxAutoExpandDepth) {
        // Nodo visible dentro del depth automático → expandir y cargar
        scheduledRef.current.add(node.key);
        void engine.expand(node.key).finally(() => {
          scheduledRef.current.delete(node.key);
        });
      }
    }
  }, [visibleRows, engine, maxAutoExpandDepth]);
}
