import type { GridColDef } from '@mui/x-data-grid';
import { DataGrid } from '@/shared/ui/DataGrid/DataGrid';
import { Pill } from '@/shared/ui/Pill/Pill';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { ExpandableResultCell } from '@/shared/ui/ExpandableResultCell/ExpandableResultCell';
import { FilterBar } from '@/shared/ui/FilterBar/FilterBar';
import PillGroup from '@/shared/ui/FilterBar/PillGroup';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import type { CertificationPersonIncident } from '../domain/campaignTypes';
import { CertificationGridNoRowsOverlay, CertificationTableMessage } from './CertificationTableMessage';
import { Pagination } from '@/shared/ui/Pagination/Pagination';
import { Button } from '@/components/ui/button';
import type { CertificationPersonReadScope, CertificationPersonIncidentQuery } from '../domain/certificationPersonRead.types';
import { useCertificationPersonIncidentPage } from '../hooks/useCertificationPersonIncidentPage';

function incidentScopeLabel(row: CertificationPersonIncident): string {
  if (row.affectedAccessCount > 0) {
    return `${row.affectedAccessCount} ${row.affectedAccessCount === 1 ? 'acceso conocido vinculado' : 'accesos conocidos vinculados'}${row.applications.length ? ` · ${row.applications.join(', ')}` : ''}`;
  }
  const message = row.severity === 'Error'
    ? 'Sin accesos conocidos vinculados. La incidencia impide completar la evaluación de la Identidad.'
    : 'Sin accesos conocidos vinculados. La incidencia afecta el resultado de la Identidad.';
  return `${message}${row.applications.length ? ` · ${row.applications.join(', ')}` : ''}`;
}

const columns: GridColDef<CertificationPersonIncident>[] = [
  { field: 'title', headerName: 'Incidencia', minWidth: 180, flex: 1,
    renderCell: ({ row }) => <CellTextStack className="py-2" primary={row.title} /> },
  { field: 'accountName', headerName: 'Cuenta / Conector', minWidth: 180, flex: 1,
    renderCell: ({ row }) => <CellTextStack className="py-2" primary={row.accountName || 'Cuenta sin resolver'} secondary={row.connectorName} /> },
  { field: 'impact', headerName: 'Impacto', minWidth: 155, flex: 0.75, sortable: false,
    renderCell: ({ row }) => <Pill size="sm" variant="slate" glowColor={row.severity === 'Error' ? 'danger' : 'warning'} showIcon>
      {row.affectsResult ? 'Afecta el resultado' : 'Advertencia informativa'}
    </Pill> },
  { field: 'message', headerName: 'Causa y siguiente paso', minWidth: 240, flex: 2,
    renderCell: ({ row }) => <ExpandableResultCell
      lines={[row.message || 'Sin detalle informado', incidentScopeLabel(row)]}
    /> },
];

export function CertificationPersonIncidents({ runId, personId, nodeKey, selectedIncidentId, tabPanel = false }: CertificationPersonReadScope & {
  selectedIncidentId?: string | null; tabPanel?: boolean;
}) {
  const table = useCertificationPersonIncidentPage({ runId, personId, nodeKey }, selectedIncidentId ?? '');
  if (table.query.isSuccess && table.unfilteredTotal === 0) return <CertificationTableMessage className="m-4 w-auto">Sin incidencias atribuibles a esta Identidad en el alcance mostrado.</CertificationTableMessage>;
  return <div className={`flex flex-1 min-h-0 flex-col ${tabPanel ? '' : 'p-4'}`}>
    {tabPanel && (
      <FilterBar variant="tab-header" className="!flex-row !items-center justify-between gap-2">
        <PillGroup
          maxVisible={3}
          wrap={false}
          groups={{
            id: 'certification-person-incident-filter',
            value: table.severity,
            onChange: value => table.changeSeverity(value as CertificationPersonIncidentQuery['severity']),
            options: [
              { label: 'Todas', value: 'all' },
              { label: 'Errores', value: 'error' },
              { label: 'Advertencias', value: 'warning' },
            ],
          }}
        />
        <SearchInput
          value={table.search}
          onSearchChange={table.changeSearch}
          placeholder="Buscar incidencia, Cuenta o Conector..."
        />
      </FilterBar>
    )}
    {table.query.isError && <div role="alert" className="px-4 text-sm text-secondary-color"><p>{table.query.error.message}</p>
      <Button variant="outline" onClick={() => { void table.query.refetch(); }}>Reintentar</Button></div>}
    <DataGrid rows={table.rows} emphasizedHeader={tabPanel} loading={table.query.isFetching}
      columns={columns} getRowId={row => row.id} getRowHeight={() => 'auto'}
      slots={{ noRowsOverlay: CertificationGridNoRowsOverlay }}
      getRowClassName={({ row }) => row.id === selectedIncidentId ? 'background-muted' : ''}
      sortingMode="server" sortModel={table.sort} onSortModelChange={table.changeSort}
      paginationMode="server" rowCount={table.total} paginationModel={{ page: table.page - 1, pageSize: table.pageSize }}
      onPaginationModelChange={value => table.changePage(value.page + 1, value.pageSize)}
      disableRowSelectionOnClick disableColumnMenu hideFooter className="flex-1 min-h-0" />
    <div className="shrink-0 px-4 pb-3 pt-2"><Pagination page={table.page} pageSize={table.pageSize} total={table.total}
      itemLabel="incidencias" minimal onPageChange={table.changePage} /></div>
  </div>;
}
