import { certificationRunNavigation } from '@/features/certification-process/domain/certificationCampaignsNavigation';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { DataTable, type DataTableColDef } from '@/shared/ui/DataTable';
import { COMPACT_DATE_COLUMN_PROPS, TableDateCell } from '@/shared/ui/DateCell/DateCell';
import { Pagination } from '@/shared/ui/Pagination/Pagination';
import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { Link } from 'react-router-dom';
import { getAccessDeviationPage } from '../api/accessDeviationsRepository';
import { translateDeviationValue } from '../domain/accessDeviationPresentation';
import type { AccessDeviationDto, AccessDeviationStateChange } from '../domain/accessDeviationTypes';

const columns: DataTableColDef<AccessDeviationDto>[] = [
  { field: 'detectedAt', headerName: 'Detección', ...COMPACT_DATE_COLUMN_PROPS, renderCell: ({ row }) => <TableDateCell value={row.detectedAt} /> },
  {
    field: 'description', headerName: 'Resultado registrado', minWidth: 160, flex: 1,
    renderCell: ({ row }) => <div className="whitespace-normal break-words text-xs font-normal text-primary-color">
      {row.description}
    </div>
  },
  {
    field: 'origin', headerName: 'Origen', flex: 0, minWidth: 120, renderCell: ({ row }) => {
      const target = row.certificationCampaignRunId ? certificationRunNavigation(row.certificationCampaignRunId) : null;
      return target ? <Link to={target.to} state={target.state} className="whitespace-normal text-xs font-normal text-primary-color underline">Ir a ejecución</Link>
        : <span className="whitespace-normal text-xs text-secondary-color">{row.accessReconciliationRunId ? 'Reconciliación' : 'Detección automática'}</span>;
    }
  },
];

const stateColumns: DataTableColDef<AccessDeviationStateChange>[] = [
  { field: 'changedAt', headerName: 'Cambio', ...COMPACT_DATE_COLUMN_PROPS, renderCell: ({ row }) => <TableDateCell value={row.changedAt} /> },
  {
    field: 'status', headerName: 'Seguimiento', minWidth: 260, flex: 1, renderCell: ({ row }) => <div className="whitespace-normal break-words text-xs font-normal text-primary-color">
      {row.previousStatus ? `${translateDeviationValue(row.previousStatus)} → ${translateDeviationValue(row.status)}`
        : `Primera detección · ${translateDeviationValue(row.status)}`}
    </div>
  },
];

export function AccessDeviationHistory({ caseId, stateHistory = [] }: { caseId: string; stateHistory?: AccessDeviationStateChange[] }) {
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const query = { view: 'history' as const, caseId, page, pageSize };
  const result = useQuery({
    ...DOMAIN_QUERIES.accessDeviations.table,
    queryKey: [...DOMAIN_QUERIES.accessDeviations.keys.table, 'history', query], queryFn: ({ signal }) => getAccessDeviationPage(query, signal),
    refetchInterval: 30_000, refetchIntervalInBackground: false
  });
  return <div className="flex min-h-0 flex-1 flex-col overflow-hidden">
    <h3 className="px-4 pb-2 pt-4 text-sm font-semibold text-primary-color">Detecciones encontradas</h3>
    {result.error && <p role="alert" className="px-4 pt-3 text-xs text-destructive">{result.error.message}</p>}
    <DataTable rows={result.data?.items ?? []} columns={columns} getRowId={row => row.detectionId!}
      loading={result.isPending || result.isPlaceholderData} rowHeight="auto" rowDividers disableHorizontalScroll className="flex-1" />
    <div className="px-4 pb-3 pt-2">
      <Pagination minimal page={result.data?.page ?? page} pageSize={pageSize} total={result.data?.total ?? 0} itemLabel="detecciones"
        onPageChange={(value, size) => { setPage(value); setPageSize(size); }} />
    </div>
    {stateHistory.length > 0 && <>
      <h3 className="border-t border-soft px-4 pb-2 pt-4 text-sm font-semibold text-primary-color">Historial de cambios de estado</h3>
      <DataTable rows={[...stateHistory].reverse()} columns={stateColumns} getRowId={row => `${row.changedAt}:${row.status}`}
        rowHeight="auto" rowDividers disableHorizontalScroll className="flex-1" />
    </>}
  </div>;
}
