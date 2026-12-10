import { useEffect, useMemo, useState } from 'react';
import { AlertCircle, KeyRound, UserRound, X } from 'lucide-react';
import { TooltipIconButton } from '@/components/TooltipIconButton';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { DataTable, DataTableGroupingControl, type DataTableColDef, type DataTableRowGrouping } from '@/shared/ui/DataTable';
import { SortableColumnButton } from '@/shared/ui/DataTable/SortableHeader';
import { FilterBar } from '@/shared/ui/FilterBar/FilterBar';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { Pagination } from '@/shared/ui/Pagination/Pagination';
import { Pill } from '@/shared/ui/Pill/Pill';
import CriticidadIndicator from '@/shared/ui/Pill/CriticidadIndicator';
import type { EntityId } from '@/shared/entityId';
import type { CertificationAccessDeviationDto, CertificationEvaluationDto } from '@/features/certification-process/domain/certificationExecution.types';
import { AccessDeviationDetailContainer } from '@/features/access-deviations/components/AccessDeviationDetailContainer';
import { useResourcePermission } from '@/features/auth/AuthContext';
import { dateTime } from '../domain/campaignPresentation';
import { FINDING_CATEGORY_LABELS, FINDING_CATEGORY_ORDER, type CertificationFindingRow } from '../domain/certificationFindings';
import { mapCertificationDeviationContext } from '../domain/certificationDeviationContext';
import { useCertificationFindingsTable } from '../hooks/useCertificationFindingsTable';
import { CertificationResultCell } from './CertificationResultCell';
import { CertificationRunFindingFilters } from './CertificationRunFindingFilters';
import { CertificationTableNoRowsOverlay } from './CertificationTableMessage';
import { cn } from '@/lib/utils';
import { Button } from '@/components/ui/button';
import type { CertificationFindingsTableModel } from '../domain/certificationFindingsTableModel';

const GROUPING_OPTIONS = [
  { value: 'type', label: 'Tipo de desvío', description: 'Separa accesos y Cuentas.' },
  { value: 'criticality', label: 'Criticidad', description: 'Agrupa por la criticidad del desvío.' },
  { value: 'person', label: 'Identidad', description: 'Agrupa los desvíos por Identidad.' },
  { value: 'none', label: 'Sin agrupar', description: 'Muestra una única lista sin separadores.' },
] as const;
const wrappedPrimary = 'whitespace-normal break-words text-sm font-normal text-primary-color';
const wrappedSecondary = 'whitespace-normal break-words text-xs font-normal text-secondary-color';
const categoryIcons = { access: <KeyRound className="size-4" />, account: <UserRound className="size-4" />, unresolved: <AlertCircle className="size-4" /> };

interface CertificationRunFindingsPresentationProps {
  runId: EntityId;
  ianaTimeZone: string;
  onRefresh?: () => void;
  onDetailOpenChange?: (open: boolean) => void;
  tabPanel?: boolean;
}

export function CertificationRunFindingsTable({ deviations, evaluations, ...presentation }: CertificationRunFindingsPresentationProps & {
  deviations: readonly CertificationAccessDeviationDto[]; evaluations: readonly CertificationEvaluationDto[];
}) {
  const table = useCertificationFindingsTable(deviations, evaluations);
  const persons = [...new Map(table.rows
    .filter(row => row.personPublicId)
    .map(row => [row.personPublicId!, {
      id: row.personPublicId!, name: row.personDisplayName, employeeNumber: row.employeeNumber,
    }])).values()]
    .sort((left, right) => left.name.localeCompare(right.name, 'es', { sensitivity: 'base' }));
  const counts = new Map<string, number>();
  if (table.grouping !== 'none') for (const row of table.filtered) {
    const key = table.grouping === 'type' ? row.category
      : table.grouping === 'criticality' ? row.criticalityLabel : row.personPublicId ?? 'sin-identidad';
    counts.set(key, (counts.get(key) ?? 0) + 1);
  }
  return <CertificationRunFindingsView {...presentation} table={{ ...table, total: table.filtered.length,
    unfilteredTotal: table.rows.length, persons, groups: [...counts].map(([key, count]) => ({
      key, count, label: table.grouping === 'person'
        ? persons.find(person => person.id === key)?.name ?? 'Cuenta sin Identidad' : key,
    })) }} />;
}

export function CertificationRunFindingsView({ runId, ianaTimeZone, onRefresh, onDetailOpenChange, tabPanel = false,
  table, loading = false, error, onRetry }: CertificationRunFindingsPresentationProps & {
    table: CertificationFindingsTableModel; loading?: boolean; error?: string | null; onRetry?: () => void;
  }) {
  const canReadDeviation = useResourcePermission('AccessDeviation.Read');
  const [selectedFinding, setSelectedFinding] = useState<CertificationFindingRow | null>(null);
  const openFinding = canReadDeviation ? selectedFinding : null;
  useEffect(() => {
    if (!canReadDeviation) setSelectedFinding(null);
  }, [canReadDeviation]);
  useEffect(() => {
    onDetailOpenChange?.(openFinding !== null);
    return () => onDetailOpenChange?.(false);
  }, [openFinding, onDetailOpenChange]);
  const rowGrouping = useMemo<DataTableRowGrouping<CertificationFindingRow> | undefined>(() => {
    if (table.grouping === 'none') return undefined;
    if (table.grouping === 'type') return {
      getRowType: row => row.category,
      groups: FINDING_CATEGORY_ORDER.map(type => ({
        type, icon: categoryIcons[type],
        title: `${FINDING_CATEGORY_LABELS[type]} · ${table.groups.find(group => group.key === type)?.count ?? 0}`
      })),
    };
    if (table.grouping === 'person') {
      const visibleGroups = new Map<string, { label: string; count: number }>();
      for (const row of table.visibleRows) {
        const key = row.personPublicId ?? 'sin-identidad';
        const current = visibleGroups.get(key);
        visibleGroups.set(key, {
          label: row.personDisplayName || 'Cuenta sin Identidad',
          count: (current?.count ?? 0) + 1,
        });
      }
      return {
        getRowType: row => row.personPublicId ?? 'sin-identidad',
        groups: [...visibleGroups].sort(([, a], [, b]) => a.label.localeCompare(b.label, 'es'))
          .map(([key, group]) => {
            return {
              type: key,
              icon: <UserRound className="size-4" />,
              title: `${group.label} · ${group.count.toLocaleString('es-AR')} ${group.count === 1 ? 'desvío' : 'desvíos'}`,
            };
          }),
      };
    }
    return {
      getRowType: row => row.criticalityLabel,
      groups: [...table.groups].sort((a, b) => a.key.localeCompare(b.key, 'es'))
        .map(group => ({ type: group.key, title: `${group.key} · ${group.count}` })),
    };
  }, [table.grouping, table.groups, table.visibleRows]);
  const ordering = (field: string, label: string) => ({
    field, headerName: label, sortable: false,
    renderHeader: () => <SortableColumnButton label={label} field={field} sort={table.sort} onSort={table.changeSort} />
  });
  const columns: DataTableColDef<CertificationFindingRow>[] = [
    {
      ...ordering('person', 'Identidad y Cuenta'), minWidth: 165, flex: 1,
      renderCell: ({ row }) => <CellTextStack primary={row.personDisplayName || 'Cuenta sin Identidad'}
        secondary={[row.accountName, row.employeeNumber].filter(Boolean).join(' · ') || '—'}
        primaryClassName={wrappedPrimary} secondaryClassName={wrappedSecondary} />
    },
    {
      ...ordering('result', 'Aplicación y resultado'), minWidth: 285, flex: 1.8,
      renderCell: ({ row }) => (
        <div className="flex min-w-0 flex-col gap-0 py-2">
          <span className="whitespace-normal break-words text-xs font-medium text-secondary-color">{row.applicationLabel}</span>
          <CertificationResultCell title={row.resultTitle} detail={row.explanation} />
        </div>
      )
    },
    {
      ...ordering('recommendation', 'Recomendación'), minWidth: 175, flex: 1,
      renderCell: ({ row }) => <span className={wrappedPrimary}>{row.recommendationLabel}</span>
    },
    {
      ...ordering('criticality', 'Criticidad'), minWidth: 105, flex: 0.6,
      renderCell: ({ row }) => (
        row.criticalityLabel === 'Sin criticidad'
          ? <span className={wrappedSecondary}>Sin criticidad</span>
          : <CriticidadIndicator value={row.severity} />
      )
    },
    {
      ...ordering('status', 'Estado'), minWidth: 100, flex: 0.55,
      renderCell: ({ row }) => (
        <Pill
          size="sm"
          variant="slate"
          glowColor={row.status === 'Open' ? 'warning' : row.status === 'Closed' ? 'success' : 'neutral'}
          showIcon
          className="!whitespace-normal break-words"
        >
          {row.statusLabel}
        </Pill>
      )
    },
    {
      ...ordering('createdAt', 'Fechas'), minWidth: 140, flex: 0.9,
      renderCell: ({ row }) => (
        <div className="grid min-w-0 gap-1 py-1 text-xs">
          <DateLine label="Creación" value={dateTime(row.createdAt || '', ianaTimeZone)} />
          <DateLine label="Modificación" value={dateTime(row.updatedAt || '', ianaTimeZone)} />
          <DateLine label="Límite" value={dateTime(row.dueDate || '', ianaTimeZone)} />
        </div>
      ),
    },
  ];
  return <div className={cn('certificationFindingsTab flex min-h-0 min-w-0 flex-1 flex-col', tabPanel ? 'gap-0' : 'gap-3')}>
    <FilterBar variant={tabPanel ? 'tab-header' : 'default'} className="!flex-row !items-center gap-2">
      <div className="min-w-0 flex-1 overflow-x-auto overflow-y-hidden pb-0.5">
        <CertificationRunFindingFilters filters={table.filters} persons={table.persons} onChange={table.setFilter} />
      </div>
      <div className="flex shrink-0 items-center gap-1.5">
        <SearchInput value={table.search} onSearchChange={table.changeSearch} placeholder="Buscar Identidad, Cuenta, acceso o desvío..." />
        {table.hasFilters && <TooltipIconButton size="xs" tooltipText="Limpiar filtros" onClick={table.clearFilters}><X className="size-4" /></TooltipIconButton>}
        <DataTableGroupingControl value={table.grouping} options={GROUPING_OPTIONS} onChange={table.changeGrouping} />
        {onRefresh && <RefreshButton onRefresh={onRefresh} />}
      </div>
    </FilterBar>
    {error && <div role="alert" className="px-4 text-sm text-secondary-color"><p>{error}</p>
      <Button variant="outline" onClick={onRetry}>Reintentar</Button></div>}
    <DataTable rows={table.visibleRows} columns={columns} getRowId={row => row.id} loading={loading}
      emphasizedHeader={tabPanel}
      selected={openFinding} onRowClick={canReadDeviation ? setSelectedFinding : undefined} rowGrouping={rowGrouping}
      getRowClassName={canReadDeviation ? undefined : () => '!cursor-default'}
      rowHeight="auto" rowDividers size="full" virtualization="off" search={table.search}
      slots={{ noRowsOverlay: CertificationTableNoRowsOverlay }}
      disableHorizontalScroll className="min-h-0 flex-1" />
    <div className={cn(tabPanel && 'px-4 pb-3 pt-2')}>
      <Pagination page={table.page} pageSize={table.pageSize} total={table.total}
        itemLabel={table.hasFilters ? `de ${table.unfilteredTotal} desvíos` : 'desvíos'}
        onPageChange={table.changePage} />
    </div>
    {openFinding && (
      <AccessDeviationDetailContainer
        asDrawer
        deviationId={openFinding.id}
        certificationContext={mapCertificationDeviationContext(openFinding, runId)}
        certificationRunId={runId}
        onClose={() => setSelectedFinding(null)}
      />
    )}
  </div>;
}

function DateLine({ label, value }: { label: string; value: string }) {
  return (
    <span className="flex min-w-0 items-baseline gap-1.5">
      <span className="shrink-0 text-secondary-color font-normal">{label}:</span>
      <span className="min-w-0 break-words text-primary-color font-normal">{value}</span>
    </span>
  );
}
