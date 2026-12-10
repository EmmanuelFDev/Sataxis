import { useEffect, useMemo, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import type { GridColDef } from '@mui/x-data-grid';
import { MoreHorizontal } from 'lucide-react';
import { DropdownTriggerButton } from '@/components/ui/DropdownListLayout';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import { hasVisibleGovernedOperation } from '@/shared/governed-operations/governedOperationSchema';
import { useEntityOperationContext } from '@/shared/governed-operations/EntityOperationContext';
import { useWatchGovernedOperationFeedback } from '@/shared/governed-operations/GovernedOperationFeedbackContext';
import { operationTaskNavigation } from '@/shared/governed-operations/operationTaskNavigation';
import { normalizeSearchText } from '@/shared/utils/textSearch';
import { DataGrid } from '@/shared/ui/DataGrid/DataGrid';
import { FilterBar } from '@/shared/ui/FilterBar/FilterBar';
import { PillGroup } from '@/shared/ui/FilterBar/PillGroup';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { Pagination } from '@/shared/ui/Pagination/Pagination';
import { Pill, type PillVariant } from '@/shared/ui/Pill/Pill';
import {
  GOVERNED_OPERATION_TABLE_STATUS_PRESENTATION,
  governedOperationStatusTooltip,
  governedOperationTablePresentation,
  type GovernedOperationTableStatus,
} from './GovernedOperationStatusPill';

interface GovernedOperationTableRow {
  id: string;
  operation: GovernedOperationSummary;
  taskLabel: string;
  taskSubtitle: string;
  statusLabel: string;
  statusVariant: PillVariant;
  statusCategory: GovernedOperationTableStatus;
}

export interface GovernedOperationsTableProps {
  purpose?: 'pending' | 'history';
  operations: readonly GovernedOperationSummary[];
  beforeNavigate?: () => boolean | Promise<boolean>;
  readOnly?: boolean;
}

const PAGE_SIZE = 10;

const STATUS_FILTER_OPTIONS = [
  { label: 'Todos', value: 'all' },
  ...Object.entries(GOVERNED_OPERATION_TABLE_STATUS_PRESENTATION).map(([value, presentation]) => ({
    label: presentation.label,
    value,
  })),
];

export function GovernedOperationsTable({
  operations,
  purpose = 'pending',
  beforeNavigate,
  readOnly = false,
}: GovernedOperationsTableProps) {
  const context = useEntityOperationContext();
  const navigate = useNavigate();
  const [search, setSearch] = useState('');
  const [statusFilter, setStatusFilter] = useState('all');
  const [page, setPage] = useState(1);
  useWatchGovernedOperationFeedback(operations.filter(
    operation => operation.taskKind !== 'AccessRemediationTask' && operation.taskKind !== 'WorkerTask',
  ));

  const rows = useMemo<GovernedOperationTableRow[]>(() => operations.filter(operation => purpose === 'history' || hasVisibleGovernedOperation(operation)).map(source => {
    const operation = readOnly ? { ...source, canManageFromContext: false } : source;
    return {
      id: operation.taskId,
      operation,
      ...governedOperationTablePresentation(operation),
    };
  }), [operations, readOnly, purpose]);
  const normalizedSearch = normalizeSearchText(search);
  const filteredRows = useMemo(() => rows.filter(row => (
    (statusFilter === 'all' || row.statusCategory === statusFilter)
    && (!normalizedSearch || normalizeSearchText(row.taskLabel).includes(normalizedSearch))
  )), [normalizedSearch, rows, statusFilter]);
  const totalPages = Math.max(1, Math.ceil(filteredRows.length / PAGE_SIZE));
  const currentPage = Math.min(page, totalPages);
  const visibleRows = useMemo(() => {
    const start = (currentPage - 1) * PAGE_SIZE;
    return filteredRows.slice(start, start + PAGE_SIZE);
  }, [currentPage, filteredRows]);

  useEffect(() => {
    if (page > totalPages) setPage(totalPages);
  }, [page, totalPages]);

  const openOperation = async (operation: GovernedOperationSummary, anchor: HTMLElement) => {
    if (context) {
      context.open({ operation, beforeNavigate, anchor });
      return;
    }
    if (beforeNavigate && !await beforeNavigate()) return;
    const navigation = operationTaskNavigation(operation);
    navigate(navigation.to, { state: navigation.state, replace: navigation.replace });
  };

  const columns = useMemo<GridColDef<GovernedOperationTableRow>[]>(() => [
    {
      field: 'taskLabel',
      headerName: 'Tarea',
      minWidth: 220,
      flex: 1.6,
      renderCell: ({ row }) => (
        <div className="flex min-w-0 flex-col justify-center gap-0.5 py-1">
          <span className="truncate text-sm font-medium text-primary-color" title={row.taskLabel}>
            {row.taskLabel}
          </span>
          {row.taskSubtitle && (
            <span className="truncate text-xs font-normal text-secondary-color" title={row.taskSubtitle}>
              {row.taskSubtitle}
            </span>
          )}
        </div>
      ),
    },
    {
      field: 'statusLabel',
      headerName: 'Estado',
      minWidth: 155,
      flex: 0.8,
      renderCell: ({ row }) => (
        <Pill
          size="sm"
          variant="slate"
          glowColor={row.statusVariant}
          showIcon
          title={governedOperationStatusTooltip(row.operation)}
        >
          {row.statusLabel}
        </Pill>
      ),
    },
    {
      field: 'actions',
      headerName: '',
      width: 56,
      minWidth: 56,
      sortable: false,
      filterable: false,
      disableColumnMenu: true,
      align: 'center',
      renderCell: ({ row }) => (
        <DropdownTriggerButton
          open={context?.menuTaskId === row.operation.taskId}
          data-operation-trigger={row.operation.taskId}
          aria-label={`Acciones de ${row.taskLabel}`}
          aria-haspopup="menu"
          aria-expanded={context?.menuTaskId === row.operation.taskId}
          onClick={event => {
            event.stopPropagation();
            void openOperation(row.operation, event.currentTarget);
          }}
        >
          <MoreHorizontal className="size-[15px] shrink-0 text-secondary-color" aria-hidden="true" />
        </DropdownTriggerButton>
      ),
    },
  ], [beforeNavigate, context, navigate]);

  return (
    <div className="flex h-full min-h-0 w-full flex-col overflow-hidden">
      <FilterBar variant="tab-header" className="shrink-0 !flex-row !items-center justify-between gap-2">
        <PillGroup
          maxVisible={3}
          wrap={false}
          groups={{
            id: 'account-pending-operation-status',
            value: statusFilter,
            onChange: value => {
              setStatusFilter(value);
              setPage(1);
            },
            options: STATUS_FILTER_OPTIONS,
          }}
        />
        <SearchInput
          value={search}
          placeholder="Buscar por nombre de tarea..."
          onSearchChange={value => {
            setSearch(value);
            setPage(1);
          }}
        />
      </FilterBar>
      <DataGrid<GovernedOperationTableRow>
        rows={visibleRows}
        columns={columns}
        size="full"
        rowHeight={56}
        hideFooter
        disableRowSelectionOnClick
        aria-label="Tareas pendientes"
        className="min-h-0 flex-1"
        sx={{ border: 0, '& .MuiDataGrid-cell': { minWidth: 0 } }}
      />
      <div className="flex shrink-0 justify-end border-t border-soft px-3">
        <div className="w-32 shrink-0">
          <Pagination
            page={currentPage}
            pageSize={PAGE_SIZE}
            total={filteredRows.length}
            itemLabel="tareas"
            minimal
            onPageChange={nextPage => setPage(nextPage)}
          />
        </div>
      </div>
    </div>
  );
}
