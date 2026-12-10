import { useEffect, useMemo, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { z } from 'zod';
import { api } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { DataTable, type DataTableColDef } from '@/shared/ui/DataTable';
import { Pagination } from '@/shared/ui/Pagination/Pagination';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import type { WorkerQueueItem } from '../domain/workerOperation.types';

const entrySchema = z.object({ entryId: z.string().uuid(), accountId: z.string().uuid(), accountName: z.string(),
  applicationId: z.string().uuid(), applicationName: z.string(), connectorId: z.string().uuid(), connectorName: z.string(),
  outcome: z.enum(['Retired', 'Retained', 'PendingVerification', 'Failed', 'Omitted']), reason: z.string() });
const pageSchema = z.object({ items: z.array(entrySchema), total: z.number(), page: z.number(), pageSize: z.number(),
  reviewed: z.number(), retired: z.number(), retained: z.number(), pendingVerification: z.number(), failed: z.number(), omitted: z.number(), isFinal: z.boolean() });
type Entry = z.infer<typeof entrySchema>;
const outcomeLabel: Record<Entry['outcome'], string> = { Retired: 'Retirado', Retained: 'Conservado',
  PendingVerification: 'Pendiente de consulta', Failed: 'Fallido', Omitted: 'Omitido' };

export function RecipientRetentionReviewResult({ item }: { item: Pick<WorkerQueueItem, 'id' | 'status' | 'resultJson'> }) {
  const [paging, setPaging] = useState({ page: 1, pageSize: 20 });
  const query = useQuery({ queryKey: [...DOMAIN_QUERIES.executionQueue.keys.item(item.id), 'recipientRetentionReview', paging],
    queryFn: async ({ signal }) => pageSchema.parse(await api.raw(`/api/executionqueue/${item.id}/recipientretentionreview?page=${paging.page}&pageSize=${paging.pageSize}`, { signal })),
    refetchOnMount: 'always' });
  const { refetch } = query;
  useEffect(() => { void refetch(); }, [item.resultJson, item.status, refetch]);
  const columns = useMemo<DataTableColDef<Entry>[]>(() => [
    { field: 'accountName', headerName: 'Cuenta y destino', flex: 2, minWidth: 230,
      renderCell: ({ row }) => <CellTextStack primary={row.accountName} secondary={`${row.applicationName} · ${row.connectorName}`} /> },
    { field: 'outcome', headerName: 'Resultado', flex: 1, minWidth: 160, renderCell: ({ row }) => outcomeLabel[row.outcome] },
    { field: 'reason', headerName: 'Motivo', flex: 3, minWidth: 260 },
  ], []);
  return <section aria-label="Resultados de la revisión de vínculos" className="space-y-3">
    <div className="flex items-center justify-between"><h3>Revisión de vínculos de Cuentas receptoras</h3>
      <RefreshButton onRefresh={() => void refetch()} loading={query.isFetching} /></div>
    {query.isError ? <p role="alert">No se pudieron consultar los resultados. Se conserva la evidencia del trabajo.</p>
      : query.data ? <>
        <p className="text-sm text-secondary-color">{item.status === 'Failed' ? 'Revisión interrumpida por un error'
          : item.status === 'Cancelled' ? 'Revisión cancelada; se conservan los resultados confirmados'
          : query.data.isFinal ? 'Revisión terminada' : 'Revisión en curso o pendiente de consultas'}.
          {' '}Revisados: {query.data.reviewed}. Retirados: {query.data.retired}. Conservados: {query.data.retained}.
          {' '}Omitidos: {query.data.omitted}. Fallidos: {query.data.failed}. Pendientes de consulta: {query.data.pendingVerification}.</p>
        <p className="text-xs text-secondary-color">Se muestra el último resultado por vínculo. Los intentos anteriores están en Eventos. La revisión conserva las Cuentas e identidades externas y no otorga ni revoca accesos físicos.</p>
        <DataTable rows={query.data.items} columns={columns} getRowId={row => row.entryId} loading={query.isFetching} />
        <Pagination {...paging} total={query.data.total} loading={query.isFetching}
          onPageChange={(page, pageSize) => setPaging({ page, pageSize })} />
      </> : <p role="status">Consultando resultados…</p>}
  </section>;
}
