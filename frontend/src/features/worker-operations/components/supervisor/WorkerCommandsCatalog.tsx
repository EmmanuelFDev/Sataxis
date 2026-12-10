import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import type { ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import PillGroup from '@/shared/ui/FilterBar/PillGroup';
import {
  SplitLayout,
  type SplitLayoutManager,
} from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalSelection } from '@/shared/hooks/useModalSelection';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import React, { useEffect, useMemo } from 'react';
import { useRememberedViewState } from '@/shared/hooks/useRememberedViewState';
import type { WorkerControlCommandDto } from '../../api/workerOperations.dto';
import { translateCommandType } from '../../domain/workerOperationPresentation';
import { useWorkerCommandsQuery } from '../../hooks/useWorkerCommandsQuery';
import { useWorkerAuxiliaryDetailNavigation } from '../../hooks/useWorkerAuxiliaryDetailNavigation';
import { getWorkerCommandColumns } from './workerCommandColumns';
import { WorkerCommandDetailContent } from './WorkerCommandDetailDrawer';
import { useTableQueryRefresh } from '@/shared/hooks/useTableQueryRefresh';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';

export interface WorkerCommandsCatalogProps {
  initialPageSize?: number;
  className?: string;
  breadcrumbActionsSlot?: React.ReactNode;
}

const COMMAND_STATUS_OPTIONS = [
  { value: 'all', label: 'Todos' },
  { value: 'Completed', label: 'Finalizado' },
  { value: 'Acknowledged', label: 'Confirmado' },
  { value: 'Requested', label: 'Solicitado' },
  { value: 'Failed', label: 'Error' },
  { value: 'Cancelled', label: 'Cancelado' },
] as const;

type WorkerCommandRow = WorkerControlCommandDto & { id: string };

function parseOptionalString(value: unknown): string | null | undefined {
  if (value === null || value === undefined) return value;
  return typeof value === 'string' ? value : undefined;
}

function parseWorkerCommandSnapshot(value: unknown): WorkerCommandRow | null {
  if (!value || typeof value !== 'object' || Array.isArray(value)) return null;
  const record = value as Record<string, unknown>;
  const id = typeof record.id === 'string' && record.id.trim() ? record.id : null;
  const commandType = typeof record.commandType === 'string' ? record.commandType : null;
  const status = typeof record.status === 'string' ? record.status : null;
  const requestedAt = typeof record.requestedAt === 'string' ? record.requestedAt : null;
  const targetWorkerName = typeof record.targetWorkerName === 'string' ? record.targetWorkerName : null;
  const reason = typeof record.reason === 'string' ? record.reason : null;
  const resultMessage = typeof record.resultMessage === 'string' ? record.resultMessage : null;
  const errorMessage = typeof record.errorMessage === 'string' ? record.errorMessage : null;
  const detailsJson = typeof record.detailsJson === 'string' ? record.detailsJson : null;
  const requestedBySysUserId = parseOptionalString(record.requestedBySysUserId);
  const requestedBySysUserPublicId = parseOptionalString(record.requestedBySysUserPublicId);
  const acknowledgedAt = parseOptionalString(record.acknowledgedAt);
  const completedAt = parseOptionalString(record.completedAt);

  if (
    !id
    || commandType === null
    || status === null
    || requestedAt === null
    || targetWorkerName === null
    || reason === null
    || resultMessage === null
    || errorMessage === null
    || detailsJson === null
    || (record.requestedBySysUserId !== undefined && requestedBySysUserId === undefined)
    || (record.requestedBySysUserPublicId !== undefined && requestedBySysUserPublicId === undefined)
    || (record.acknowledgedAt !== undefined && acknowledgedAt === undefined)
    || (record.completedAt !== undefined && completedAt === undefined)
  ) return null;

  return {
    id,
    commandType,
    status,
    requestedAt,
    targetWorkerName,
    reason,
    resultMessage,
    errorMessage,
    detailsJson,
    requestedBySysUserId,
    requestedBySysUserPublicId,
    acknowledgedAt,
    completedAt,
  };
}

export const WorkerCommandsCatalog: React.FC<WorkerCommandsCatalogProps> = ({
  initialPageSize = 10,
  className = '',
  breadcrumbActionsSlot,
}) => {
  const [page, setPage] = useRememberedViewState('worker-operations:commands:page', 1);
  const [pageSize, setPageSize] = useRememberedViewState('worker-operations:commands:page-size', initialPageSize);
  const [statusFilter, setStatusFilter] = useRememberedViewState('worker-operations:commands:status', '');
  const [sort, setSort] = useRememberedViewState<ColumnSort | null>(
    'worker-operations:commands:sort',
    { field: 'CommandType', direction: 'asc' },
  );

  const query = useWorkerCommandsQuery({
    page,
    pageSize,
    status: statusFilter,
    sortBy: sort?.field,
    sortDir: sort?.direction,
  });
  const { refresh, refreshing } = useTableQueryRefresh({
    queryKeys: [DOMAIN_QUERIES.workerControlCommands.keys.table],
  });

  const commands = query.data?.items ?? [];
  const total = query.data?.total ?? 0;

  const rows = useMemo(() => {
    return commands.map((cmd, index) => ({
      ...cmd,
      id: `${cmd.commandType}-${cmd.requestedAt}-${cmd.targetWorkerName || 'all'}-${index}`,
    }));
  }, [commands]);
  const detailNavigation = useWorkerAuxiliaryDetailNavigation({
    items: rows,
    idKey: 'workerCommandId',
    snapshotKey: 'workerCommandSnapshot',
    parseSnapshot: parseWorkerCommandSnapshot,
    tab: 'commands',
    scope: 'worker:command',
  });
  const modalManager = useModalManager<WorkerControlCommandDto & { id: string }>();

  useModalSelection({
    manager: modalManager,
    id: detailNavigation.selectedId,
    mode: detailNavigation.selectedId ? 'view' : null,
    ready: !detailNavigation.selectedId || Boolean(detailNavigation.selectedItem),
    closeWhenUnselected: true,
  });

  useEffect(() => {
    if (
      detailNavigation.selectedItem
      && modalManager.selectedItem?.id !== detailNavigation.selectedItem.id
    ) {
      modalManager.setSelectedItem(detailNavigation.selectedItem);
    }
  }, [detailNavigation.selectedItem, modalManager.selectedItem?.id, modalManager.setSelectedItem]);

  const manager: SplitLayoutManager<WorkerControlCommandDto & { id: string }> = {
    ...modalManager,
    openView: async (command) => {
      detailNavigation.selectItem(command);
      return true;
    },
    openEdit: async (command) => {
      detailNavigation.selectItem(command);
      return true;
    },
    closeModal: async () => {
      detailNavigation.clearSelection();
      return true;
    },
    setSelectedItem: (command) => {
      if (command) detailNavigation.selectItem(command);
      else detailNavigation.clearSelection();
    },
    setSelectedId: (id) => {
      const command = rows.find(row => String(row.id) === String(id));
      if (command) detailNavigation.selectItem(command);
      else if (id === null) detailNavigation.clearSelection();
    },
  };

  const columns = useMemo(
    () =>
      getWorkerCommandColumns({
        sort,
        onSort: (field) => {
          setSort((prev) => {
            if (prev?.field !== field) return { field, direction: 'asc' };
            return prev.direction === 'asc' ? { field, direction: 'desc' } : null;
          });
        },
        onViewMore: detailNavigation.selectItem,
      }),
    [detailNavigation.selectItem, sort]
  );

  return (
    <div className={`flex flex-col flex-1 h-full min-h-0 ${className}`}>
      <SplitLayout<WorkerControlCommandDto & { id: string }>
        rows={rows}
        columns={columns}
        getRowId={(row) => row.id}
        getItemTitle={(row) => translateCommandType(row.commandType)}
        total={total}
        page={page}
        pageSize={pageSize}
        onPageChange={(newPage, newPageSize) => {
          setPage(newPage);
          setPageSize(newPageSize);
        }}
        manager={manager}
        selected={detailNavigation.selectedItem}
        filterSlot={
          <PillGroup
            maxVisible={3}
            wrap={false}
            groups={{
              id: 'worker-command-status',
              options: COMMAND_STATUS_OPTIONS,
              value: statusFilter || 'all',
              onChange: (val: string) => {
                setStatusFilter(val === 'all' ? '' : val);
                setPage(1);
              },
            }}
          />
        }
        layoutMode="drawer"
        breadcrumbActionsSlot={breadcrumbActionsSlot}
        loading={query.isPending || refreshing}
        paginationMode="normal"
        showListHeader={false}
        entitySingular="comando"
        entityPlural="comandos"
        actionsSlot={
          <RefreshButton onRefresh={refresh} loading={query.isPending || refreshing} />
        }
        editTitle={detailNavigation.selectedItem
          ? translateCommandType(detailNavigation.selectedItem.commandType)
          : 'Detalle del comando'}
        editSlot={(command) => (
          <WorkerCommandDetailContent command={command} />
        )}
      />
    </div>
  );
};
