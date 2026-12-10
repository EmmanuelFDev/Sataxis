import { useState } from 'react';
import type { GridColDef } from '@mui/x-data-grid';
import { AlertCircle } from 'lucide-react';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { SortableColumnButton } from '@/shared/ui/DataTable/SortableHeader';
import { PillGroup } from '@/shared/ui/FilterBar/PillGroup';
import { Pill } from '@/shared/ui/Pill/Pill';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { TableFilters, type TableFilterDefinition } from '@/shared/ui/TableFilters';
import type { EntityId } from '@/shared/entityId';
import type { CertificationRunIncidentSummaryDto } from '../../../domain/certificationExecution.types';
import { useCertificationRunIncidentsQuery } from '../../../hooks/useCertificationRunIncidentsQuery';
import { Button } from '@/components/ui/button';
import { CertificationIncidentDetail } from './CertificationIncidentDetail';
import { CERTIFICATION_INCIDENT_REASON_OPTIONS } from '../../../domain/certificationIncidentReasons';

export function CertificationRunIncidentsTab({ runId, onRefresh }: {
  runId: EntityId; onRefresh: () => void;
}) {
  const table = useCertificationRunIncidentsQuery(runId);
  const [selected, setSelected] = useState<CertificationRunIncidentSummaryDto | null>(null);
  const filters: TableFilterDefinition[] = [{
    kind: 'single-select',
    id: 'incident-reason',
    label: 'Causa',
    icon: <AlertCircle />,
    value: table.reason,
    emptyValue: 'all',
    options: [{ value: 'all', label: 'Todas las causas' }, ...CERTIFICATION_INCIDENT_REASON_OPTIONS],
    buscador: true,
    searchPlaceholder: 'Buscar causa...',
    onValueChange: table.changeReason,
  }];
  const ordering = (field: string, label: string) => ({ field, headerName: label, sortable: false,
    renderHeader: () => <SortableColumnButton field={field} label={label} sort={table.sort} onSort={table.changeSort} /> });
  const columns: GridColDef<CertificationRunIncidentSummaryDto>[] = [
    {
      ...ordering('person', 'Persona / Cuenta'),
      flex: 1.1,
      minWidth: 140,
      renderCell: ({ row }) => (
        <CellTextStack
          primary={row.personName || 'Sin Persona atribuida'}
          secondary={row.incident.accountName || 'Cuenta sin resolver'}
        />
      ),
    },
    {
      ...ordering('title', 'Incidencia'),
      flex: 1.3,
      minWidth: 170,
      renderCell: ({ row }) => (
        <CellTextStack
          primary={row.incident.title}
          secondary={row.incident.affectsResult ? (
            <span className="inline-flex items-center gap-1.5">
              <span className="size-1.5 shrink-0 rounded-full bg-rose-500" aria-hidden="true" />
              <span>Afecta el resultado</span>
            </span>
          ) : undefined}
        />
      ),
    },
    {
      ...ordering('connector', 'Conector / Aplicaciones'),
      flex: 1.2,
      minWidth: 160,
      renderCell: ({ row }) => (
        <CellTextStack
          primary={row.incident.connectorName}
          secondary={row.incident.applications.join(', ')}
        />
      ),
    },
    {
      ...ordering('affected', 'Accesos afectados'),
      flex: 0.8,
      minWidth: 120,
      renderCell: ({ row }) => {
        const count = row.incident.affectedAccessCount;
        return (
          <Pill size="sm" variant="slate">
            {count === 0 ? 'Sin accesos' : `${count.toLocaleString('es-AR')} ${count === 1 ? 'acceso' : 'accesos'}`}
          </Pill>
        );
      },
    },
  ];
  if (table.query.error) return <div role="alert" className="p-4 text-sm text-secondary-color">
    <p>{table.query.error.message}</p>
    <Button variant="outline" onClick={() => void table.query.refetch()}>Reintentar</Button>
  </div>;
  return <SplitLayout<CertificationRunIncidentSummaryDto> layoutMode="drawer" drawerWidth="extra-wide" disableHorizontalScroll
    filterBarVariant="tab-header"
    hasTabs
    title="Incidencias de la ejecución" entitySingular="incidencia" entityPlural="incidencias"
    rows={table.rows} columns={columns} getRowId={row => row.id} getItemTitle={row => row.incident.title}
    selected={selected} onSelect={setSelected} loading={table.query.isFetching}
    editTitle="Detalle de incidencia" rowHeight="auto"
    editSlot={row => <CertificationIncidentDetail key={`${runId}:${row.id}`} row={row} runId={runId} />}
    total={table.total} totalCount={table.counts.total} page={table.page} pageSize={table.pageSize}
    onPageChange={table.changePage} search={table.search} onSearchChange={table.changeSearch}
    searchPlaceholder="Buscar Persona, Cuenta, Conector o incidencia..."
    hasActiveFilters={Boolean(table.search.trim()) || table.reason !== 'all' || table.accessFilter !== 'all'} onClearFilters={table.clear}
    filterSlot={(
      <div className="flex flex-nowrap items-center gap-2">
        <PillGroup
          maxVisible={3}
          wrap={false}
          groups={{
            id: 'incident-access-filter',
            value: table.accessFilter,
            onChange: table.changeAccessFilter,
            options: [
              { label: <>Todos <span className="ml-1 opacity-60">{table.counts.total}</span></>, value: 'all' },
              { label: <>Con accesos <span className="ml-1 opacity-60">{table.counts.withAccesses}</span></>, value: 'with-accesses' },
              { label: <>Sin accesos <span className="ml-1 opacity-60">{table.counts.withoutAccesses}</span></>, value: 'without-accesses' },
            ],
          }}
        />
        <TableFilters filters={filters} />
      </div>
    )}
    refreshSlot={<RefreshButton onRefresh={() => { void table.query.refetch(); onRefresh(); }} />} />;
}
