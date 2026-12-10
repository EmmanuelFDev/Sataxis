import type { GridColDef } from '@mui/x-data-grid';
import { technicalJsonForDisplay } from '@/utils/display';
import { DataGrid } from '@/shared/ui/DataGrid/DataGrid';
import { nextColumnSort, SortableColumnButton } from '@/shared/ui/DataTable/SortableHeader';
import { Pagination } from '@/shared/ui/Pagination/Pagination';
import { ActionModalLayout } from '@/shared/ui/Modal/ActionModalLayout';
import { InlineCallout } from '@/shared/ui/InlineCallout';
import { COMPACT_DATE_COLUMN_PROPS, TableDateCell } from '@/shared/ui/DateCell/DateCell';
import { createGovernanceTasksColumn } from '@/shared/ui/GovernedOperationStatusPill/governanceTasksColumn';
import type { EntityId } from '@/shared/entityId';
import { useScheduledRunHistory } from '../hooks/useScheduledRunHistory';
import type { ScheduledJobRun } from '../domain/scheduledJob.types';
import { ScheduledStatusPill } from '../domain/scheduledJobPresentation';

export interface ScheduledRunHistoryModalProps {
  jobId: EntityId | null;
  title?: string;
  open: boolean;
  onClose: () => void;
}

function resolveRunResultMessage(row: ScheduledJobRun): string {
  if (row.detailsJson) {
    try {
      const parsed = JSON.parse(row.detailsJson);
      if (parsed?.error) return String(parsed.error);
      if (parsed?.summary) return String(parsed.summary);
    } catch {
      // ignore JSON parse error
    }
  }
  return row.resultMessage || '-';
}

export function ScheduledRunHistoryModal({
  jobId,
  title,
  open,
  onClose,
}: ScheduledRunHistoryModalProps) {
  const history = useScheduledRunHistory(jobId, open);
  const changeSort = (field: string) => history.changeSort(nextColumnSort(history.sort, field));

  const columns: GridColDef<ScheduledJobRun>[] = [
    {
      field: 'startedAt',
      headerName: 'Inicio',
      sortable: false,
      renderHeader: () => <SortableColumnButton label="Inicio" field="startedAt" sort={history.sort} onSort={changeSort} />,
      ...COMPACT_DATE_COLUMN_PROPS,
      renderCell: ({ row }) => <TableDateCell value={row.startedAt} />,
    },
    {
      field: 'finishedAt',
      headerName: 'Fin',
      sortable: false,
      renderHeader: () => <SortableColumnButton label="Fin" field="finishedAt" sort={history.sort} onSort={changeSort} />,
      ...COMPACT_DATE_COLUMN_PROPS,
      renderCell: ({ row }) => <TableDateCell value={row.finishedAt} />,
    },
    {
      field: 'result',
      headerName: 'Resultado',
      renderHeader: () => <SortableColumnButton label="Resultado" field="result" sort={history.sort} onSort={changeSort} />,
      flex: 1,
      sortable: false,
      renderCell: ({ row }) => {
        const text = resolveRunResultMessage(row);
        return (
          <span className="sharedPill px-0 text-primary-color truncate font-normal" title={text}>
            {technicalJsonForDisplay(text)}
          </span>
        );
      },
    },
    {
      field: 'status',
      headerName: 'Estado',
      sortable: false,
      renderHeader: () => <SortableColumnButton label="Estado" field="status" sort={history.sort} onSort={changeSort} />,
      maxWidth: 200,
      flex: 1,
      renderCell: ({ row }) => <ScheduledStatusPill status={row.status} />,
    },
    createGovernanceTasksColumn<ScheduledJobRun>({ getOperations: row => row.pendingOperations }),
  ];

  const resolvedTitle = title || history.jobInfo?.name || 'Bitácora de ejecuciones';

  return (
    <ActionModalLayout
      open={open}
      onClose={onClose}
      title={resolvedTitle}
      subtitle={`Historial de ejecuciones para ${resolvedTitle}`}
      modalWidth="wide"
      modalHeight="auto"
      bodyClassName="!min-h-0"
    >
      <div className="flex flex-col gap-3 w-full">
        {history.error && (
          <InlineCallout tone="danger" size="sm">
            {history.error}
          </InlineCallout>
        )}

        <div className="w-full overflow-hidden rounded-lg border border-soft">
          <DataGrid<ScheduledJobRun>
            rows={history.items}
            columns={columns}
            getRowId={row => String(row.id)}
            loading={history.isLoading}
            autoHeight
            hideFooter
            size="sm"
          />
        </div>

        <Pagination
          page={history.page}
          pageSize={history.pageSize}
          total={history.total}
          loading={history.isFetching}
          itemLabel="ejecuciones"
          onPageChange={history.changePage}
        />
      </div>
    </ActionModalLayout>
  );
}
