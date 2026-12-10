import type { GridColDef } from '@mui/x-data-grid';
import { DataGrid } from '@/shared/ui/DataGrid/DataGrid';
import { Pagination } from '@/shared/ui/Pagination/Pagination';
import { Button } from '@/components/ui/button';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import type { UnclassifiedExternalAccessPage, UnclassifiedExternalAccessRow } from '../domain/campaignTypes';
import { CertificationGridNoRowsOverlay, CertificationTableMessage } from './CertificationTableMessage';
import { FilterBar } from '@/shared/ui/FilterBar/FilterBar';
import { cn } from '@/lib/utils';

const columns: GridColDef<UnclassifiedExternalAccessRow>[] = [
  { field: 'accessCode', headerName: 'Acceso externo', minWidth: 200, flex: 1,
    renderCell: ({ row }) => <CellTextStack className="py-2" primary={row.accessCode} secondary={row.externalReference}
      secondaryClassName="!whitespace-normal break-words" /> },
  { field: 'accountName', headerName: 'Cuenta / Conector', minWidth: 180, flex: 1,
    renderCell: ({ row }) => <CellTextStack className="py-2" primary={row.accountName} secondary={row.connectorName} /> },
  { field: 'classification', headerName: 'Observación', minWidth: 180, flex: 1 },
];

interface Props {
  data?: UnclassifiedExternalAccessPage;
  loading: boolean;
  error: boolean;
  onRetry: () => void;
  page: number;
  pageSize: number;
  onPageChange: (page: number, pageSize: number) => void;
  tabPanel?: boolean;
}

export function CertificationPersonUnclassifiedAccesses({ data, loading, error, onRetry, page, pageSize, onPageChange, tabPanel = false }: Props) {
  return <div className={cn('flex flex-1 min-h-0 flex-col', tabPanel ? 'gap-0' : 'gap-3 p-4')}>
    {tabPanel ? (
      <FilterBar variant="tab-header">
        <p className="text-xs text-secondary-color">Observaciones externas fuera del alcance certificado. No alteran el resultado ni los desvíos de la Identidad.</p>
      </FilterBar>
    ) : (
      <p className="text-xs text-secondary-color">Observaciones externas fuera del alcance certificado. No alteran el resultado ni los desvíos de la Identidad.</p>
    )}
    {error ? <CertificationTableMessage role="alert">
      <span>No se pudieron cargar los accesos no catalogados. </span><Button onClick={onRetry}>Reintentar</Button>
    </CertificationTableMessage> : <>
      {!loading && data?.totalCount === 0
        ? <CertificationTableMessage>Sin accesos no catalogados atribuibles a esta Identidad en el alcance mostrado.</CertificationTableMessage>
        : <div className="flex flex-1 min-h-0 flex-col">
          <DataGrid rows={data?.items ?? []} columns={columns} loading={loading} emphasizedHeader={tabPanel}
            getRowId={row => row.id}
            slots={{ noRowsOverlay: CertificationGridNoRowsOverlay }}
            getRowHeight={() => 'auto'} disableRowSelectionOnClick disableColumnMenu hideFooter
            paginationMode="server" rowCount={data?.totalCount ?? 0}
            paginationModel={{ page: page - 1, pageSize }} className="flex-1 min-h-0" />
        </div>}
      {(data?.totalCount ?? 0) > 0 ? (
        <div className={cn(tabPanel && 'px-4 pb-3 pt-2')}>
          <Pagination page={page} pageSize={pageSize} total={data?.totalCount ?? 0} loading={loading}
            itemLabel="observaciones" pageSizeOptions={[10, 20, 50]} onPageChange={onPageChange} />
        </div>
      ) : null}
    </>}
  </div>;
}
