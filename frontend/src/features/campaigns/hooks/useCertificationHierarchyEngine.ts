import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import type { AnyRecord } from '@/utils/display';
import { nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { orderCampaignDetail } from '../domain/campaignDetailOrdering';
import {
  buildCertificationHierarchy,
  buildCertificationOrphanAccounts,
} from '../domain/certificationHierarchy';
import type {
  CertificationOrphanAccountRow,
  HierarchyNode,
  HierarchyParentPagination,
  ICertificationHierarchyDataSource,
} from '../domain/certificationHierarchy.types';
import { certificationHierarchyRepository } from '../api/certificationHierarchyRepository';
import { toHierarchyNodes } from '../adapters/certificationHierarchyAdapter';

/**
 * Estado cargado de una jerarquía. Una ejecución certificada es inmutable, por lo que se conserva en memoria
 * mientras dure la sesión y se reutiliza al volver a montar el hook (pestaña o detalle reabierto).
 */
interface HierarchySnapshot {
  nodesByKey: Map<string, HierarchyNode>;
  childKeysByParent: Map<string, string[]>;
  expandedKeys: Set<string>;
  paginationByParent: Map<string, HierarchyParentPagination>;
  loadedPages: Set<string>;
}

const HIERARCHY_SNAPSHOT_LIMIT = 20;
const hierarchySnapshotCache = new Map<string, HierarchySnapshot>();

function saveHierarchySnapshot(key: string, snapshot: HierarchySnapshot) {
  hierarchySnapshotCache.delete(key);
  hierarchySnapshotCache.set(key, snapshot);
  if (hierarchySnapshotCache.size > HIERARCHY_SNAPSHOT_LIMIT) {
    const oldest = hierarchySnapshotCache.keys().next().value;
    if (oldest !== undefined) hierarchySnapshotCache.delete(oldest);
  }
}

export interface UseCertificationHierarchyEngineOptions {
  runId: string;
  initialLoadDepth?: number;
  initialExpandedDepth?: number;
  initialOrphanCount?: number;
  pageSize?: number;
  dataSource?: ICertificationHierarchyDataSource;
  evaluations?: AnyRecord[];
  personResults?: unknown[];
  technicalScopeApplications?: unknown[];
  evidenceSources?: unknown[];
  allowLocalFallback?: boolean;
}

export function useCertificationHierarchyEngine({
  runId,
  initialLoadDepth = 0,
  initialExpandedDepth = 0,
  initialOrphanCount,
  pageSize = 50,
  dataSource = certificationHierarchyRepository,
  evaluations = [],
  personResults = [],
  technicalScopeApplications = [],
  evidenceSources = [],
  allowLocalFallback = true,
}: UseCertificationHierarchyEngineOptions) {
  const snapshotKey = `${runId}:${pageSize}`;
  const initialSnapshot = runId ? hierarchySnapshotCache.get(snapshotKey) : undefined;

  // Estado normalizado
  const [nodesByKey, setNodesByKey] = useState<Map<string, HierarchyNode>>(() => initialSnapshot?.nodesByKey ?? new Map());
  const [childKeysByParent, setChildKeysByParent] = useState<Map<string, string[]>>(() => initialSnapshot?.childKeysByParent ?? new Map());
  const [expandedKeys, setExpandedKeys] = useState<Set<string>>(() => initialSnapshot?.expandedKeys ?? new Set());
  const [loadingParentKeys, setLoadingParentKeys] = useState<Set<string>>(() => (runId && !initialSnapshot ? new Set(['']) : new Set()));
  const [rootSettledRunId, setRootSettledRunId] = useState<string | null>(() => (initialSnapshot ? runId : null));
  const [errorByParent, setErrorByParent] = useState<Map<string, string>>(() => new Map());
  const [paginationByParent, setPaginationByParent] = useState<Map<string, HierarchyParentPagination>>(() => initialSnapshot?.paginationByParent ?? new Map());

  // Estado de conexión / modo
  const [isRemoteAvailable, setIsRemoteAvailable] = useState<boolean>(true);
  const [isFallbackActive, setIsFallbackActive] = useState<boolean>(false);

  // Cuentas huérfanas bajo demanda
  const [orphanSectionOpen, setOrphanSectionOpen] = useState(false);
  const [orphanLoading, setOrphanLoading] = useState(false);
  const [orphanError, setOrphanError] = useState<string | null>(null);
  const [orphanItems, setOrphanItems] = useState<CertificationOrphanAccountRow[]>([]);
  const [orphanTotalCount, setOrphanTotalCount] = useState<number>(initialOrphanCount ?? 0);
  const [orphanPage, setOrphanPage] = useState(1);
  const [orphanPageSize] = useState(25);
  const [orphanSort, setOrphanSort] = useState<ColumnSort | null>({ field: 'platform', direction: 'asc' });

  // Refs de control de ciclo de vida
  const abortControllerRef = useRef<AbortController | null>(null);
  const inFlightRequestsRef = useRef<Map<string, Promise<unknown>>>(new Map());
  const loadedPagesRef = useRef<Set<string>>(new Set()); // cacheKey = `${runId}:${parentKey}:${page}`

  const nodesByKeyRef = useRef<Map<string, HierarchyNode>>(new Map());
  const fallbackOptionsRef = useRef({
    evaluations,
    personResults,
    technicalScopeApplications,
    evidenceSources,
  });
  fallbackOptionsRef.current = {
    evaluations,
    personResults,
    technicalScopeApplications,
    evidenceSources,
  };

  // Fallback perezoso: sólo se construye si realmente se activa el modo fallback
  const fallbackDataRef = useRef<{
    hierarchy: ReturnType<typeof buildCertificationHierarchy> | null;
    orphans: ReturnType<typeof buildCertificationOrphanAccounts> | null;
  }>({ hierarchy: null, orphans: null });

  const getOrCreateFallbackHierarchy = useCallback(() => {
    if (!fallbackDataRef.current.hierarchy) {
      const opts = fallbackOptionsRef.current;
      fallbackDataRef.current.hierarchy = buildCertificationHierarchy(
        opts.evaluations,
        opts.personResults,
        opts.technicalScopeApplications,
        opts.evidenceSources,
      );
    }
    return fallbackDataRef.current.hierarchy;
  }, []);

  const getOrCreateFallbackOrphans = useCallback(() => {
    if (!fallbackDataRef.current.orphans) {
      const opts = fallbackOptionsRef.current;
      fallbackDataRef.current.orphans = buildCertificationOrphanAccounts(
        opts.evaluations,
        opts.technicalScopeApplications,
      );
    }
    return fallbackDataRef.current.orphans;
  }, []);

  // Cargar una página para un padre dado (o raíz si parentKey === '')
  const fetchParentPage = useCallback(
    async (
      parentKey: string,
      pageToFetch: number,
      signal?: AbortSignal,
      throwOnError = false,
    ) => {
      const cacheKey = `${runId}:${parentKey}:${pageToFetch}:${pageSize}`;
      if (loadedPagesRef.current.has(cacheKey)) {
        return;
      }

      // Deduplicación en vuelo
      const existingPromise = inFlightRequestsRef.current.get(cacheKey);
      if (existingPromise) {
        return existingPromise;
      }

      setLoadingParentKeys(prev => {
        const next = new Set(prev);
        next.add(parentKey);
        return next;
      });
      setErrorByParent(prev => {
        if (!prev.has(parentKey)) return prev;
        const next = new Map(prev);
        next.delete(parentKey);
        return next;
      });

      const promise = (async () => {
        try {
          let ancestor = nodesByKeyRef.current.get(parentKey);
          while (ancestor && ancestor.type !== 'Application') {
            ancestor = ancestor.parentKey ? nodesByKeyRef.current.get(ancestor.parentKey) : undefined;
          }
          const result = await dataSource.fetchNodePage(
            runId,
            parentKey,
            pageToFetch,
            pageSize,
            signal,
            ancestor?.key,
          );

          if (!result.parentFound && parentKey !== '') {
            throw new Error('El nodo ya no está disponible en esta ejecución.');
          }

          // Determinar depth del nivel
          let currentDepth = 0;
          if (parentKey !== '') {
            const parentNode = nodesByKeyRef.current.get(parentKey);
            currentDepth = parentNode ? parentNode.depth + 1 : 1;
          }

          const domainNodes = toHierarchyNodes(result.items, parentKey || null, currentDepth);
          const replacingFallbackRoot = parentKey === ''
            && pageToFetch === 1
            && isFallbackActiveRef.current;

          setNodesByKey(prev => {
            const next = replacingFallbackRoot ? new Map<string, HierarchyNode>() : new Map(prev);
            for (const node of domainNodes) {
              next.set(node.key, node);
            }
            nodesByKeyRef.current = next;
            return next;
          });

          setChildKeysByParent(prev => {
            const next = replacingFallbackRoot ? new Map<string, string[]>() : new Map(prev);
            const currentKeys = pageToFetch === 1 ? [] : (next.get(parentKey) ?? []);
            const newKeys = domainNodes.map(n => n.key);
            // Evitar duplicados
            const keySet = new Set(currentKeys);
            for (const k of newKeys) {
              if (!keySet.has(k)) {
                currentKeys.push(k);
                keySet.add(k);
              }
            }
            next.set(parentKey, currentKeys);
            childKeysByParentRef.current = next;
            return next;
          });

          setPaginationByParent(prev => {
            const next = replacingFallbackRoot
              ? new Map<string, HierarchyParentPagination>()
              : new Map(prev);
            const currentTotal = (pageToFetch - 1) * pageSize + domainNodes.length;
            next.set(parentKey, {
              page: pageToFetch,
              pageSize,
              totalCount: result.totalCount,
              hasMore: currentTotal < result.totalCount,
            });
            return next;
          });

          if (replacingFallbackRoot) {
            isFallbackActiveRef.current = false;
            setExpandedKeys(new Set());
            setIsFallbackActive(false);
          }
          if (parentKey === '') setIsRemoteAvailable(true);

          loadedPagesRef.current.add(cacheKey);
          return domainNodes;
        } catch (err) {
          if (signal?.aborted) {
            return;
          }
          const message = err instanceof Error ? err.message : 'No se pudieron cargar los elementos.';
          if (!allowLocalFallback) {
            setErrorByParent(prev => new Map(prev).set(parentKey, message));
            if (parentKey === '') setIsRemoteAvailable(false);
            if (throwOnError) throw err instanceof Error ? err : new Error(message);
            return;
          }
          if (parentKey === '' && pageToFetch === 1) {
            // Falla la raíz remota: activar fallback si está disponible
            setErrorByParent(prev => {
              const next = new Map(prev);
              next.set('', message);
              return next;
            });
            setIsRemoteAvailable(false);
            setIsFallbackActive(true);
            const fallback = getOrCreateFallbackHierarchy();
            // Adaptar fallback al estado normalizado
            const flatFallbackNodes = new Map<string, HierarchyNode>();
            const fallbackChildren = new Map<string, string[]>();

            function indexFallbackNode(node: (typeof fallback)[0], pKey: string | null, depth: number) {
              const domainNode: HierarchyNode = {
                key: node.key,
                parentKey: pKey,
                type: node.type,
                code: node.code,
                name: node.name,
                isAdditionalLaborRoleGroup: node.isAdditionalLaborRoleGroup,
                statistics: { ...node.statistics },
                hasChildren: node.children.length > 0,
                depth,
                person: node.person ? { ...node.person } : undefined,
              };
              flatFallbackNodes.set(node.key, domainNode);
              const childKeys = node.children.map(c => c.key);
              fallbackChildren.set(node.key, childKeys);
              for (const child of node.children) {
                indexFallbackNode(child, node.key, depth + 1);
              }
            }

            const rootKeys: string[] = [];
            for (const root of fallback) {
              rootKeys.push(root.key);
              indexFallbackNode(root, null, 0);
            }
            fallbackChildren.set('', rootKeys);

            nodesByKeyRef.current = flatFallbackNodes;
            childKeysByParentRef.current = fallbackChildren;
            isFallbackActiveRef.current = true;
            setNodesByKey(flatFallbackNodes);
            setChildKeysByParent(fallbackChildren);
            setPaginationByParent(new Map([['', { page: 1, pageSize: rootKeys.length, totalCount: rootKeys.length, hasMore: false }]]));
          } else {
            setErrorByParent(prev => {
              const next = new Map(prev);
              next.set(parentKey, message);
              return next;
            });
          }

          if (throwOnError) {
            throw err instanceof Error ? err : new Error(message);
          }
        } finally {
          inFlightRequestsRef.current.delete(cacheKey);
          setLoadingParentKeys(prev => {
            const next = new Set(prev);
            next.delete(parentKey);
            return next;
          });
        }
      })();

      inFlightRequestsRef.current.set(cacheKey, promise);
      return promise;
    },
    [allowLocalFallback, dataSource, getOrCreateFallbackHierarchy, pageSize, runId],
  );

  // Inicialización y precarga controlada por nivel
  useEffect(() => {
    if (!runId) return;

    // Reset de estado ante cambio de runId
    const controller = new AbortController();
    abortControllerRef.current = controller;
    inFlightRequestsRef.current.clear();
    loadedPagesRef.current.clear();
    fallbackDataRef.current = { hierarchy: null, orphans: null };
    nodesByKeyRef.current = new Map();
    childKeysByParentRef.current = new Map();
    isFallbackActiveRef.current = false;

    // Jerarquía ya cargada en esta sesión: se reutiliza sin volver a consultar al servidor
    const snapshot = hierarchySnapshotCache.get(snapshotKey);
    if (snapshot) {
      loadedPagesRef.current = new Set(snapshot.loadedPages);
      nodesByKeyRef.current = snapshot.nodesByKey;
      childKeysByParentRef.current = snapshot.childKeysByParent;
      setNodesByKey(snapshot.nodesByKey);
      setChildKeysByParent(snapshot.childKeysByParent);
      setExpandedKeys(snapshot.expandedKeys);
      setPaginationByParent(snapshot.paginationByParent);
      setRootSettledRunId(runId);
      setLoadingParentKeys(new Set());
      setErrorByParent(new Map());
      setIsRemoteAvailable(true);
      setIsFallbackActive(false);
      setOrphanSectionOpen(false);
      setOrphanItems([]);
      setOrphanTotalCount(initialOrphanCount ?? 0);
      setOrphanPage(1);
      setOrphanError(null);
      return () => {
        controller.abort();
      };
    }

    setNodesByKey(new Map());
    setChildKeysByParent(new Map());
    setExpandedKeys(new Set());
    setRootSettledRunId(null);
    setLoadingParentKeys(runId ? new Set(['']) : new Set());
    setErrorByParent(new Map());
    setPaginationByParent(new Map());
    setIsRemoteAvailable(true);
    setIsFallbackActive(false);

    // Huérfanas
    setOrphanSectionOpen(false);
    setOrphanItems([]);
    setOrphanTotalCount(initialOrphanCount ?? 0);
    setOrphanPage(1);
    setOrphanError(null);

    // Carga inicial de la raíz (depth 0)
    void (async () => {
      const rootNodes = (await fetchParentPage('', 1, controller.signal)) as HierarchyNode[] | undefined;
      if (controller.signal.aborted) return;
      setRootSettledRunId(runId);

      // Si se activó modo fallback
      if (isFallbackActiveRef.current) {
        if (initialExpandedDepth > 0) {
          const keysToExpand = new Set<string>();
          function expandFallbackLevel(parentKey: string, currentDepth: number) {
            if (currentDepth > initialExpandedDepth) return;
            const childKeys = childKeysByParentRef.current.get(parentKey) ?? [];
            for (const cKey of childKeys) {
              const node = nodesByKeyRef.current.get(cKey);
              if (node && node.hasChildren) {
                keysToExpand.add(node.key);
                expandFallbackLevel(node.key, currentDepth + 1);
              }
            }
          }
          const rootKeys = childKeysByParentRef.current.get('') ?? [];
          for (const rKey of rootKeys) {
            const node = nodesByKeyRef.current.get(rKey);
            if (node && node.hasChildren) {
              keysToExpand.add(node.key);
              expandFallbackLevel(node.key, 2);
            }
          }
          setExpandedKeys(keysToExpand);
        }
        return;
      }

      if (!rootNodes || rootNodes.length === 0) return;

      // Si initialLoadDepth > 0, precargar niveles de forma ordenada con concurrencia controlada
      if (initialLoadDepth > 0) {
        let currentParents = rootNodes.filter(n => n.hasChildren);
        for (let depth = 1; depth <= initialLoadDepth; depth += 1) {
          if (controller.signal.aborted || currentParents.length === 0) break;

          // Expandir si initialExpandedDepth lo abarca
          if (depth <= initialExpandedDepth) {
            const keysToExpand = currentParents.map(p => p.key);
            setExpandedKeys(prev => {
              const next = new Set(prev);
              for (const k of keysToExpand) {
                next.add(k);
              }
              return next;
            });
          }

          // Precarga concurrente con límite de 4
          const concurrencyLimit = 4;
          const nextLevelNodes: HierarchyNode[] = [];
          for (let i = 0; i < currentParents.length; i += concurrencyLimit) {
            if (controller.signal.aborted) break;
            const slice = currentParents.slice(i, i + concurrencyLimit);
            const results = await Promise.all(
              slice.map(p => fetchParentPage(p.key, 1, controller.signal)),
            );
            for (const r of results) {
              if (Array.isArray(r)) {
                for (const node of r) {
                  if (node.hasChildren) {
                    nextLevelNodes.push(node);
                  }
                }
              }
            }
          }
          currentParents = nextLevelNodes;
        }
      }
    })();

    return () => {
      controller.abort();
    };
  // eslint-disable-next-line react-hooks/exhaustive-deps -- initialOrphanCount sólo se usa como valor inicial
  }, [fetchParentPage, initialExpandedDepth, initialLoadDepth, runId, snapshotKey]);

  // Carga de cuentas huérfanas bajo demanda
  useEffect(() => {
    if (!runId || !orphanSectionOpen) return;

    if (isFallbackActive) {
      const fallbackOrphans = getOrCreateFallbackOrphans();
      const ordered = orderCampaignDetail(
        fallbackOrphans,
        orphanSort,
        (row, field) => {
          if (field === 'state') return [row.state];
          const value =
            field === 'platform'
              ? row.technicalPlatformName
              : field === 'application'
                ? row.applicationName
                : row.accountName;
          return [/^(Plataforma|Aplicación|Cuenta) no identificada$/.test(value) ? null : value];
        },
        row => row.key,
      );
      setOrphanTotalCount(ordered.length);
      const start = (orphanPage - 1) * orphanPageSize;
      setOrphanItems(ordered.slice(start, start + orphanPageSize).map(entry => entry.row));
      return;
    }

    const controller = new AbortController();
    setOrphanLoading(true);
    setOrphanError(null);

    dataSource
      .fetchOrphanAccounts(
        runId,
        orphanPage,
        orphanPageSize,
        orphanSort?.field,
        orphanSort?.direction,
        controller.signal,
      )
      .then(res => {
        if (controller.signal.aborted) return;
        setOrphanItems(res.items);
        setOrphanTotalCount(res.totalCount);
      })
      .catch(err => {
        if (controller.signal.aborted) return;
        setOrphanError(err instanceof Error ? err.message : 'No se pudieron cargar las cuentas huérfanas.');
      })
      .finally(() => {
        if (!controller.signal.aborted) {
          setOrphanLoading(false);
        }
      });

    return () => {
      controller.abort();
    };
  }, [
    dataSource,
    getOrCreateFallbackOrphans,
    isFallbackActive,
    orphanPage,
    orphanPageSize,
    orphanSectionOpen,
    orphanSort,
    runId,
  ]);

  const childKeysByParentRef = useRef<Map<string, string[]>>(new Map());
  const isFallbackActiveRef = useRef<boolean>(false);

  // Conserva lo cargado para reutilizarlo al volver a montar (no se guarda el modo fallback)
  useEffect(() => {
    if (!runId || isFallbackActive || rootSettledRunId !== runId || !childKeysByParent.has('')) return;
    saveHierarchySnapshot(snapshotKey, {
      nodesByKey,
      childKeysByParent,
      expandedKeys,
      paginationByParent,
      loadedPages: new Set(loadedPagesRef.current),
    });
  }, [childKeysByParent, expandedKeys, isFallbackActive, nodesByKey, paginationByParent, rootSettledRunId, runId, snapshotKey]);

  // Operaciones de expansión
  const expand = useCallback(
    async (nodeKey: string) => {
      setExpandedKeys(prev => {
        if (prev.has(nodeKey)) return prev;
        const next = new Set(prev);
        next.add(nodeKey);
        return next;
      });

      if (!isFallbackActiveRef.current && !childKeysByParentRef.current.has(nodeKey)) {
        await fetchParentPage(nodeKey, 1, abortControllerRef.current?.signal);
      }
    },
    [fetchParentPage],
  );

  const collapse = useCallback((nodeKey: string) => {
    setExpandedKeys(prev => {
      if (!prev.has(nodeKey)) return prev;
      const next = new Set(prev);
      next.delete(nodeKey);
      return next;
    });
  }, []);

  const toggleExpand = useCallback(
    async (nodeKey: string) => {
      if (expandedKeys.has(nodeKey)) {
        collapse(nodeKey);
        return;
      }

      await expand(nodeKey);
    },
    [collapse, expand, expandedKeys],
  );

  const loadMore = useCallback(
    async (parentKey: string) => {
      const pagination = paginationByParent.get(parentKey);
      if (!pagination || !pagination.hasMore || loadingParentKeys.has(parentKey)) {
        return;
      }
      await fetchParentPage(parentKey, pagination.page + 1, abortControllerRef.current?.signal);
    },
    [fetchParentPage, loadingParentKeys, paginationByParent],
  );

  const retry = useCallback(
    async (parentKey: string) => {
      const pagination = paginationByParent.get(parentKey);
      const pageToFetch = pagination ? pagination.page : 1;
      // Eliminar de páginas cargadas para forzar re-fetch
      const cacheKey = `${runId}:${parentKey}:${pageToFetch}:${pageSize}`;
      loadedPagesRef.current.delete(cacheKey);
      return fetchParentPage(parentKey, pageToFetch, abortControllerRef.current?.signal, true);
    },
    [fetchParentPage, pageSize, paginationByParent, runId],
  );

  const getChildren = useCallback(
    (parentKey: string): HierarchyNode[] => {
      const keys = childKeysByParent.get(parentKey) ?? [];
      const result: HierarchyNode[] = [];
      for (const k of keys) {
        const node = nodesByKey.get(k);
        if (node) result.push(node);
      }
      return result;
    },
    [childKeysByParent, nodesByKey],
  );

  const rootKeys = useMemo(() => childKeysByParent.get('') ?? [], [childKeysByParent]);
  const isRootLoading = Boolean(runId)
    && (rootSettledRunId !== runId || loadingParentKeys.has(''));
  const rootError = errorByParent.get('') ?? null;
  const rootPagination = paginationByParent.get('');

  return {
    runId,
    // Nodos e identidad
    rootKeys,
    nodesByKey,
    childKeysByParent,
    expandedKeys,
    loadingParentKeys,
    errorByParent,
    paginationByParent,
    // Consultas y estado
    isRootLoading,
    rootError,
    rootHasMore: Boolean(rootPagination?.hasMore),
    isRemoteAvailable,
    isFallbackActive,
    // Helpers
    getNode: (key: string) => nodesByKey.get(key),
    getChildren,
    isExpanded: (key: string) => expandedKeys.has(key),
    isLoading: (parentKey: string) => loadingParentKeys.has(parentKey),
    getError: (parentKey: string) => errorByParent.get(parentKey) ?? null,
    getPagination: (parentKey: string) => paginationByParent.get(parentKey),
    // Acciones
    expand,
    collapse,
    toggleExpand,
    loadMore,
    retry,
    // Cuentas huérfanas bajo demanda
    orphanAccounts: {
      items: orphanItems,
      totalCount: orphanTotalCount,
      page: orphanPage,
      pageSize: orphanPageSize,
      loading: orphanLoading,
      error: orphanError,
      isOpen: orphanSectionOpen,
      toggle: () => setOrphanSectionOpen(prev => !prev),
      setPage: (p: number) => setOrphanPage(p),
      sort: orphanSort,
      sortField: (field: string) => {
        setOrphanSort(prev => nextColumnSort(prev, field));
        setOrphanPage(1);
      },
    },
  };
}

export type CertificationHierarchyEngine = ReturnType<typeof useCertificationHierarchyEngine>;
