import { useEffect, useRef } from 'react';
import type { GridColDef, GridRenderCellParams } from '@mui/x-data-grid';
import { ChevronRight, Eye } from 'lucide-react';
import { cn } from '@/lib/utils';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import type { HierarchyNode } from '../domain/certificationHierarchy.types';
import type { CertificationHierarchyTableRow } from '../adapters/certificationHierarchyRows';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { Pill } from '@/shared/ui/Pill/Pill';
import { Skeleton } from '@/components/ui/skeleton';
import { Button } from '@/components/ui/button';
import { certificationHierarchyLevelLabel } from '../domain/certificationHierarchyPresentation';

export interface CertificationHierarchyColumnActions {
  isExpanded: (key: string) => boolean;
  isLoading: (parentKey: string) => boolean;
  onToggleExpand: (key: string) => void;
  onLoadMore?: (parentKey: string) => void;
  onRetry: (parentKey: string) => void;
  onOpenPerson: (node: HierarchyNode) => void;
  getVisualOrder: (rowId: string) => number;
  /**
   * Se llama cuando un nodo con hijos entra al viewport real del browser.
   * El receptor decide si cargar sus hijos según el depth y el estado del engine.
   */
  onNodeVisibilityChange?: (
    key: string,
    depth: number,
    visualOrder: number,
    isVisible: boolean,
  ) => void;
}

function formatPercentage(value: number) {
  return `${value.toLocaleString('es-AR', { maximumFractionDigits: 1 })} %`;
}

// ─────────────────────────────────────────────────────────────────────────────
// NodeNameCell: celda de nombre con IntersectionObserver nativo por nodo.
// Notifica entradas y salidas cuando el elemento tiene dimensiones reales.
// La cola sólo conserva trabajo para nodos que continúan dentro del viewport.
// ─────────────────────────────────────────────────────────────────────────────

interface NodeNameCellProps {
  node: HierarchyNode;
  isExpanded: boolean;
  actions: CertificationHierarchyColumnActions;
  indentPx: number;
  visualOrder: number;
}

function NodeNameCell({ node, isExpanded, actions, indentPx, visualOrder }: NodeNameCellProps) {
  const cellRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const el = cellRef.current;
    // Solo observar nodos que tienen hijos para cargar
    if (!el || !node.hasChildren || !actions.onNodeVisibilityChange) return;

    let wasVisible = false;

    const observer = new IntersectionObserver(
      ([entry]) => {
        const isVisible = entry.isIntersecting && entry.intersectionRect.height > 0;
        if (isVisible === wasVisible) return;

        wasVisible = isVisible;
        actions.onNodeVisibilityChange?.(node.key, node.depth, visualOrder, isVisible);
      },
      {
        // Threshold 0: dispara en cuanto 1px entra al viewport
        threshold: 0,
        // Sin rootMargin: solo cuando realmente es visible
      },
    );

    observer.observe(el);
    return () => {
      observer.disconnect();
      if (wasVisible) {
        actions.onNodeVisibilityChange?.(node.key, node.depth, visualOrder, false);
      }
    };
    // Re-registrar si cambia el nodo o las acciones
  }, [node.key, node.depth, node.hasChildren, actions, visualOrder]);

  const hasChildren = Boolean(node.hasChildren);
  return (
    <div
      ref={cellRef}
      className="flex items-center gap-2 py-1 overflow-hidden w-full h-full"
      style={{ paddingLeft: `${indentPx}px` }}
    >
      <div
        onClick={(e) => {
          if (hasChildren) {
            e.stopPropagation();
            actions.onToggleExpand(node.key);
          }
        }}
        className={cn(
          'h-full w-8 -ml-2 flex items-center justify-center select-none shrink-0',
          hasChildren
            ? 'cursor-pointer text-slate-700 dark:text-slate-200 hover:text-slate-950 transition-colors group/expand'
            : 'pointer-events-none',
        )}
        title={hasChildren ? (isExpanded ? 'Contraer' : 'Expandir') : undefined}
        aria-hidden={!hasChildren}
      >
        {hasChildren && (
          <ChevronRight
            className={cn(
              'h-4 w-4 stroke-[2.5] text-slate-700 dark:text-slate-200 group-hover/expand:text-slate-950 transition-transform duration-200 pointer-events-none shrink-0',
              isExpanded && 'rotate-90 text-primary-color group-hover/expand:text-primary-color',
            )}
          />
        )}
      </div>
      <CellTextStack
        primary={node.name}
        secondary={certificationHierarchyLevelLabel(node)}
      />
    </div>
  );
}

function AutomaticNextPageCell({
  parentKey,
  depth,
  actions,
}: {
  parentKey: string;
  depth: number;
  actions: CertificationHierarchyColumnActions;
}) {
  const cellRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const element = cellRef.current;
    if (!element || !actions.onLoadMore) return;

    const observer = new IntersectionObserver(([entry]) => {
      if (entry.isIntersecting && !actions.isLoading(parentKey)) {
        actions.onLoadMore?.(parentKey);
      }
    }, { threshold: 0 });

    observer.observe(element);
    return () => observer.disconnect();
  }, [actions, parentKey]);

  return (
    <div
      ref={cellRef}
      role="status"
      aria-label="Cargando más resultados"
      className="flex h-full w-full items-center gap-3 overflow-hidden"
      style={{ paddingLeft: `${depth * 24 + 32}px`, paddingRight: '8px' }}
    >
      <Skeleton className="h-3.5 w-28 shrink-0 rounded-sm" />
      <Skeleton className="h-3 w-16 shrink-0 rounded-sm opacity-60" />
    </div>
  );
}

// ─────────────────────────────────────────────────────────────────────────────
// Definición de columnas
// ─────────────────────────────────────────────────────────────────────────────

export function createCertificationHierarchyColumns(
  actions: CertificationHierarchyColumnActions,
): GridColDef<CertificationHierarchyTableRow>[] {
  return [
    {
      field: 'name',
      headerName: 'Nombre',
      flex: 2,
      minWidth: 320,
      renderCell: (params: GridRenderCellParams<CertificationHierarchyTableRow>) => {
        const row = params.row;
        const indentPx = row.depth > 0 ? row.depth * 24 : 0;

        if (row.kind === 'loading') {
          return (
            <div
              className="flex items-center gap-3 w-full h-full overflow-hidden"
              style={{ paddingLeft: `${indentPx + 32}px`, paddingRight: '8px' }}
            >
              <Skeleton className="h-3.5 rounded-sm shrink-0" style={{ width: 120 }} />
              <Skeleton className="h-3 rounded-sm opacity-60 shrink-0" style={{ width: 80 }} />
            </div>
          );
        }

        if (row.kind === 'error') {
          return (
            <div
              className="flex h-full w-full min-w-0 items-center gap-2 overflow-hidden py-1 pr-2 text-xs text-rose-600"
              style={{ paddingLeft: `${indentPx + 32}px` }}
            >
              <span
                className="min-w-0 flex-1 truncate"
                title={`No se pudo cargar: ${row.message}`}
              >
                No se pudo cargar ({row.message})
              </span>
              <Button
                type="button"
                variant="ghost"
                size="xs"
                className="ml-auto shrink-0"
                onClick={() => actions.onRetry(row.parentKey)}
              >
                Reintentar
              </Button>
            </div>
          );
        }

        if (row.kind === 'loadMore') {
          return (
            <AutomaticNextPageCell
              parentKey={row.parentKey}
              depth={row.depth}
              actions={actions}
            />
          );
        }

        if (row.kind !== 'node') return null;

        return (
          <NodeNameCell
            node={row.node}
            isExpanded={actions.isExpanded(row.node.key)}
            actions={actions}
            indentPx={indentPx}
            visualOrder={actions.getVisualOrder(row.id)}
          />
        );
      },
    },
    {
      field: 'conformity',
      headerName: 'Estado',
      flex: 3,
      minWidth: 660,
      renderCell: (params: GridRenderCellParams<CertificationHierarchyTableRow>) => {
        if (params.row.kind === 'loading') {
          return (
            <div className="flex items-center gap-2 h-full w-full px-3">
              <Skeleton className="h-5 w-20 rounded-full" />
              <Skeleton className="h-5 w-28 rounded-full" />
              <Skeleton className="h-5 w-20 rounded-full opacity-60" />
            </div>
          );
        }
        if (params.row.kind !== 'node') return null;
        const node = params.row.node;
        const stats = node.statistics;
        const incompleteCoverageTooltip = 'Identidades cuya evaluación en esta rama no pudo concluirse. Pueden tener accesos conformes y desvíos conocidos. Porcentaje sobre las Identidades de esta rama.';
        const deviationTooltip = 'Identidades con evaluación completa y desvíos de accesos o de Cuentas en esta rama. Las Identidades con cobertura incompleta se cuentan por separado. Porcentaje sobre las Identidades de esta rama.';

        // Presentación específica para nodos individuales de Persona
        if (node.type === 'Person') {
          const hasIncompleteCoverage = stats.coverageIncomplete > 0;
          const hasDeviations = !hasIncompleteCoverage && stats.deviation > 0;
          const noApplicable = stats.noApplicableAccess > 0;

          return (
            <div className="flex items-center gap-1.5 h-full text-xs flex-nowrap overflow-hidden">
              {!hasIncompleteCoverage && !hasDeviations && (
                <Pill variant="slate" size="sm" showIcon glowColor="emerald"
                  title={noApplicable
                    ? 'Identidad conforme: evaluación completa, sin desvíos y sin accesos necesarios dentro del alcance de esta rama.'
                    : 'Identidad conforme: evaluación completa y sin desvíos de accesos ni de Cuentas en esta rama.'}>
                  Conforme
                </Pill>
              )}
              {hasDeviations && (
                <Pill
                  variant="slate"
                  size="sm"
                  showIcon
                  glowColor="amber"
                  title={deviationTooltip}
                >
                  Con desvíos
                </Pill>
              )}
              {hasIncompleteCoverage && (
                <Pill
                  variant="slate"
                  size="sm"
                  showIcon
                  glowColor="zinc"
                  title={incompleteCoverageTooltip}
                >
                  Cobertura incompleta
                </Pill>
              )}
            </div>
          );
        }

        // Presentación agregada para nodos contenedores (Área, Puesto, Rol, Plataforma, etc.)
        return (
          <div className="flex items-center gap-1.5 h-full text-xs flex-nowrap overflow-hidden">
            <Pill variant="slate" size="sm" title="Identidades únicas alcanzadas por esta rama. Una Identidad puede aparecer en varias ramas; sus totales no se suman entre ramas.">
              {stats.people} {stats.people === 1 ? 'identidad' : 'identidades'}
            </Pill>
            <Pill
              variant="slate"
              size="sm"
              showIcon
              glowColor="emerald"
              title="Identidades con evaluación completa y sin desvíos en esta rama, incluidas quienes no necesitan accesos. Porcentaje sobre las Identidades de esta rama."
            >
              {stats.ok} {stats.ok === 1 ? 'conforme' : 'conformes'} ({formatPercentage(stats.okPercentage ?? 0)})
            </Pill>
            <Pill
              variant="slate"
              size="sm"
              showIcon
              glowColor="amber"
              title={deviationTooltip}
            >
              {stats.deviation} con desvíos ({formatPercentage(stats.deviationPercentage ?? 0)})
            </Pill>
            <Pill
              variant="slate"
              size="sm"
              showIcon
              glowColor="zinc"
              title={incompleteCoverageTooltip}
            >
              {stats.coverageIncomplete} con cobertura incompleta ({formatPercentage(stats.coverageIncompletePercentage ?? 0)})
            </Pill>
          </div>
        );
      },
    },
    {
      field: 'actions',
      headerName: '',
      sortable: false,
      filterable: false,
      disableColumnMenu: true,
      minWidth: 48,
      width: 48,
      align: 'right',
      headerAlign: 'right',
      renderCell: (params: GridRenderCellParams<CertificationHierarchyTableRow>) => {
        if (params.row.kind !== 'node') return null;
        const node = params.row.node;
        if (node.type !== 'Person' || !node.person?.id) return null;

        return (
          <div className="flex items-center justify-end h-full w-full pr-1">
            <TableButtonDropdown
              headerMode="none"
              buttons={[
                <DropdownListItem
                  key="view"
                  icon={<Eye className="size-4 text-inherit" />}
                  label="Ver detalle"
                  onClick={() => actions.onOpenPerson(node)}
                />,
              ]}
            />
          </div>
        );
      },
    },
  ];
}
