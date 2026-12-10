import { useCallback, useEffect, useMemo, useState } from 'react';
import { DataTable } from '@/shared/ui/DataTable/DataTable';
import { Pagination } from '@/shared/ui/Pagination/Pagination';
import type { HierarchyNode } from '../domain/certificationHierarchy.types';
import type { CertificationHierarchyEngine } from '../hooks/useCertificationHierarchyEngine';
import {
  buildCertificationHierarchyPage,
  toCertificationHierarchyRows,
  type CertificationHierarchyTableRow,
} from '../adapters/certificationHierarchyRows';
import { createCertificationHierarchyColumns } from './certificationHierarchyColumns';
import { useSequentialExpansionQueue } from '../hooks/useSequentialExpansionQueue';
import { usePagedHierarchyLoader } from '../hooks/usePagedHierarchyLoader';
import type { CertificationHierarchyLoadingPolicy } from '../domain/certificationHierarchyLoadingPolicy';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { CertificationTableNoRowsOverlay } from './CertificationTableMessage';


export interface CertificationHierarchyTreeTableProps {
  engine: CertificationHierarchyEngine;
  onOpenPerson: (node: HierarchyNode) => void;
  loadingPolicy: CertificationHierarchyLoadingPolicy;
}

/**
 * Tabla de jerarquía que usa el DataTable del sistema de diseño.
 * En modo viewport la carga de hijos se dispara al entrar en pantalla. En modo
 * paginado se resuelve la página completa bajo un overlay y la grilla mantiene
 * su propio scroll, sin modificar el alto del layout padre.
 */
export function CertificationHierarchyTreeTable({
  engine,
  onOpenPerson,
  loadingPolicy,
}: CertificationHierarchyTreeTableProps) {
  const { notifyPromise } = useToastNotification();
  const configuredPageSize = loadingPolicy.mode === 'paged'
    ? Math.max(1, Math.trunc(loadingPolicy.pageSize))
    : 10;
  const paginationDepth = loadingPolicy.mode === 'paged'
    ? Math.max(0, Math.trunc(loadingPolicy.paginationDepth))
    : 0;
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(configuredPageSize);

  useEffect(() => {
    setPage(1);
    setPageSize(configuredPageSize);
  }, [configuredPageSize, engine.runId, loadingPolicy.mode]);

  const allRows = useMemo(() => toCertificationHierarchyRows(engine), [engine]);
  const isInitialRootLoading = engine.isRootLoading && allRows.length === 0;

  const pagedLoader = usePagedHierarchyLoader({
    enabled: loadingPolicy.mode === 'paged',
    engine,
    rows: allRows,
    page,
    pageSize,
    paginationDepth,
    maxAutoExpandDepth: loadingPolicy.maxAutoExpandDepth,
  });

  const pagedData = useMemo(
    () => loadingPolicy.mode === 'paged'
      ? buildCertificationHierarchyPage(
        allRows,
        page,
        pageSize,
        paginationDepth,
      )
      : null,
    [allRows, loadingPolicy.mode, page, pageSize, paginationDepth],
  );

  useEffect(() => {
    if (!pagedData) return;
    setPage(current => current === pagedData.page ? current : pagedData.page);
  }, [pagedData]);

  const rows = pagedData?.rows ?? allRows;
  const visualOrderByRowId = useMemo(
    () => new Map(rows.map((row, index) => [row.id, index])),
    [rows],
  );

  const getVisualOrder = useCallback(
    (rowId: string) => visualOrderByRowId.get(rowId) ?? Number.MAX_SAFE_INTEGER,
    [visualOrderByRowId],
  );

  const { setNodeVisibility } = useSequentialExpansionQueue(engine, {
    maxAutoExpandDepth: loadingPolicy.maxAutoExpandDepth,
    levelDelayMs: loadingPolicy.observerSettleMs,
  });

  const handleNodeVisibilityChange = useCallback(
    (key: string, depth: number, visualOrder: number, isVisible: boolean) => {
      setNodeVisibility(key, depth, visualOrder, isVisible);
    },
    [setNodeVisibility],
  );

  const handleLoadMore = useCallback(
    (parentKey: string) => void engine.loadMore(parentKey),
    [engine],
  );

  const handleRetry = useCallback(
    (parentKey: string) => {
      const scopeLabel = parentKey ? 'la rama' : 'la jerarquía';
      void notifyPromise(
        engine.retry(parentKey),
        {
          loading: `Reintentando cargar ${scopeLabel}...`,
          success: `Se reanudó la carga de ${scopeLabel}.`,
          errorMessage: `No se pudo reintentar la carga de ${scopeLabel}.`,
        },
        { title: 'Jerarquía de certificación' },
      ).catch(() => undefined);
    },
    [engine, notifyPromise],
  );

  const columns = useMemo(
    () =>
      createCertificationHierarchyColumns({
        isExpanded: engine.isExpanded,
        isLoading: engine.isLoading,
        onToggleExpand: engine.toggleExpand,
        onLoadMore: loadingPolicy.mode === 'viewport' ? handleLoadMore : undefined,
        onRetry: handleRetry,
        onOpenPerson,
        getVisualOrder,
        onNodeVisibilityChange: loadingPolicy.mode === 'viewport'
          ? handleNodeVisibilityChange
          : undefined,
      }),
    [
      engine.isExpanded,
      engine.isLoading,
      engine.retry,
      engine.toggleExpand,
      getVisualOrder,
      handleLoadMore,
      handleNodeVisibilityChange,
      handleRetry,
      loadingPolicy.mode,
      onOpenPerson,
    ],
  );

  return (
    <div className="flex h-full min-h-0 w-full flex-1 flex-col overflow-hidden">
      <DataTable<CertificationHierarchyTableRow>
        rows={rows}
        columns={columns}
        getRowId={(row) => row.id}
        onRowClick={(row) => {
          if (row.kind !== 'node') return;
          if (row.node.type === 'Person' && row.node.person?.id) {
            onOpenPerson(row.node);
            return;
          }
          if (row.node.hasChildren) {
            engine.toggleExpand(row.node.key);
          }
        }}
        rowHeight={52}
        columnHeaderHeight={40}
        showColumnHeaders={true}
        slots={{ noRowsOverlay: CertificationTableNoRowsOverlay }}
        loading={
          isInitialRootLoading
          || (loadingPolicy.mode === 'paged' && pagedLoader.isLoading)
        }
        size="full"
        className={isInitialRootLoading && loadingPolicy.mode === 'viewport'
          ? 'h-full min-h-[18rem] flex-1 overflow-hidden border-none'
          : 'h-full min-h-0 flex-1 overflow-hidden border-none'}
        rowDividers={true}
      />

      {loadingPolicy.mode === 'paged' && (
        <div className="shrink-0">
          <Pagination
            page={page}
            pageSize={pageSize}
            total={pagedData?.totalBranches ?? 0}
            loading={pagedLoader.isLoading}
            itemLabel="ramas"
            pageSizeOptions={[10, 25, 50, 100]}
            onPageChange={(nextPage, nextPageSize) => {
              setPage(nextPage);
              setPageSize(nextPageSize);
            }}
          />
        </div>
      )}
    </div>
  );
}
