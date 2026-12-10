import { visibleEntityOperations, entityOperationMetadataSchema } from '@/shared/governed-operations/governedEntityState';
import { WRAP_TEXT_COLUMN } from '@/shared/ui/DataTable/wrapTextColumns';
import type { GridColDef } from "@mui/x-data-grid";
import { useMemo } from "react";
import { SortableColumnButton, nextColumnSort, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { StatusIndicatorPill } from "@/components/PriorityPill";
import CriticidadIndicator from '@/shared/ui/Pill/CriticidadIndicator';
import { TableButtonDropdown } from "@/components/shared/tables/TableButtonDropdown";
import { DeleteButton, ViewDetailButton } from "@/components/shared/actions/TableActions";
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { Power } from 'lucide-react';
import { canToggleConfiguredStatus, configuredStatusActionLabel } from '@/shared/status/configuredStatus';
import { governedWorkActiveOf } from '../domain/businessApplicationModel';
import { CellTextStack } from "../../../shared/ui/CellTextStack/CellTextStack";
import { DataGrid } from "../../../shared/ui/DataGrid/DataGrid";
import { TableWrap } from "../../../shared/ui/TableWrap/TableWrap";
import { GovernedOperationStatusCell } from '@/shared/ui/GovernedOperationStatusPill/GovernedOperationStatusCell';
import { AnyRecord, t } from "../../../utils/display";
import { businessProcessIdsOf } from "../domain/businessApplicationModel";
import type { BusinessProcessItem } from "@/features/business-processes";
import type { AppDetail } from './BusinessApplicationDetailPanels';

interface BusinessApplicationsTableProps {
  sort?: ColumnSort | null;
  onSort?: (sort: ColumnSort | null) => void;
  applications: AnyRecord[];
  businessProcessMap: Map<string, BusinessProcessItem>;
  onOpen: (application: AnyRecord) => void | Promise<void>;
  onToggleStatus?: (application: AnyRecord) => void | Promise<void>;
  canToggleStatus?: (status: string) => boolean;
  onDelete?: (application: AppDetail['application']) => void | Promise<void>;
  statusChangingId?: string | null;
  loading?: boolean;
  pagination?: {
    page: number;
    pageSize: number;
    total: number;
    onPageChange: (page: number, pageSize: number) => void;
  };
}

function valueOf(record: AnyRecord, ...keys: string[]) {
  for (const key of keys) {
    const value = record[key] ?? record[key.charAt(0).toUpperCase() + key.slice(1)];
    if (value !== undefined && value !== null && String(value).trim() !== "") return String(value);
  }
  return "";
}

export function useBusinessApplicationColumns({ businessProcessMap, onOpen, onToggleStatus, canToggleStatus, onDelete, statusChangingId = null,
  loading = false, sort, onSort }: Pick<BusinessApplicationsTableProps,
    'businessProcessMap' | 'onOpen' | 'onToggleStatus' | 'canToggleStatus' | 'onDelete' | 'statusChangingId' | 'loading' | 'sort' | 'onSort'>) {
  return useMemo<GridColDef<AnyRecord>[]>(
    () => [
      {
        field: "name",
        headerName: "Nombre",
        renderHeader: () => <SortableColumnButton label="Nombre" field="name" sort={sort ?? null} onSort={field => onSort?.(nextColumnSort(sort ?? null, field))} />,
        flex: 1,
        minWidth: 240,
        renderCell: (params) => (
          <CellTextStack
            primary={valueOf(params.row, "name")}
            secondary={valueOf(params.row, "code")}
          />
        ),
      },
      {
        field: "businessProcessIds",
        sortable: false,
        headerName: "Procesos de negocio",
        flex: 1,
        minWidth: 210,
        renderCell: (params) => {
          const labels = businessProcessIdsOf(params.row)
            .map(id => businessProcessMap.get(String(id))?.name)
            .filter(Boolean);
          return <span className="text-sm font-normal text-primary-color truncate">{labels.join(" · ") || "-"}</span>;
        },
      },
      {
        field: "criticality",
        headerName: "Criticidad",
        renderHeader: () => <SortableColumnButton label="Criticidad" field="criticality" sort={sort ?? null} onSort={field => onSort?.(nextColumnSort(sort ?? null, field))} />,
        minWidth: 120,
        maxWidth: 180,
        flex: 0.45,
        renderCell: (params) => (
          <CriticidadIndicator value={valueOf(params.row, "criticality")} />
        ),
      },
      {
        ...WRAP_TEXT_COLUMN,
        field: "governance",
        headerName: "Tareas pendientes",
        renderHeader: () => <SortableColumnButton label="Tareas pendientes" field="governance" sort={sort ?? null} onSort={field => onSort?.(nextColumnSort(sort ?? null, field))} />,
        minWidth: 200,
        flex: 0,
        sortable: false,
        filterable: false,
        disableColumnMenu: true,
        renderCell: (params) => {
          const operations = visibleEntityOperations(entityOperationMetadataSchema.parse(params.row));
          return <GovernedOperationStatusCell operations={operations} />;
        },
      },
      {
        field: "status",
        headerName: "Estado",
        renderHeader: () => <SortableColumnButton label="Estado" field="status" sort={sort ?? null} onSort={field => onSort?.(nextColumnSort(sort ?? null, field))} />,
        minWidth: 150,
        width: 150,
        flex: 0,
        renderCell: (params) => <StatusIndicatorPill value={t(valueOf(params.row, "status") || "Active")} minimal={false} />,
      },
      {
        field: "actions",
        headerName: "",
        sortable: false,
        minWidth: 100,
        width: 100,
        flex: 0,
        filterable: false,
        disableColumnMenu: true,
        renderCell: (params) => (
          <TableButtonDropdown
            headerMode="none"
            buttons={[
              <ViewDetailButton
                key="open"
                label="Ver"
                onClick={() => void onOpen(params.row)}
              />,
              ...(onToggleStatus && (canToggleStatus?.(valueOf(params.row, 'status')) ?? true) ? [<DropdownListItem
                key="status"
                icon={<Power className="h-4 w-4" />}
                label={configuredStatusActionLabel(valueOf(params.row, 'status'))}
                isDisabled={loading || statusChangingId !== null || governedWorkActiveOf(params.row)
                  || !canToggleConfiguredStatus(valueOf(params.row, 'status'))}
                onClick={() => void onToggleStatus(params.row)}
              />] : []),
              ...(onDelete ? [<DeleteButton key="delete" isDanger
                disabled={loading || statusChangingId !== null || governedWorkActiveOf(params.row)}
                onClick={() => void onDelete(params.row)} />] : []),
            ]}
          />
        ),
      },
    ],
    [businessProcessMap, onOpen, onToggleStatus, canToggleStatus, onDelete, statusChangingId, loading, sort, onSort]
  );

}

export function BusinessApplicationsTable({
  applications,
  businessProcessMap,
  onOpen,
  onToggleStatus,
  onDelete,
  statusChangingId,
  loading = false,
  pagination,
  sort,
  onSort,
}: BusinessApplicationsTableProps) {
  const columns = useBusinessApplicationColumns({
    businessProcessMap, onOpen, onToggleStatus, onDelete,
    statusChangingId, loading, sort, onSort
  });

  return (
    <TableWrap>
      <DataGrid<AnyRecord>
        size="full"
        rows={applications}
        columns={columns}
        sortingMode="server"
        sortModel={sort ? [{ field: sort.field, sort: sort.direction }] : []}
        onSortModelChange={model => onSort?.(model[0]?.sort ? { field: model[0].field, direction: model[0].sort } : null)}
        loading={loading}
        {...(pagination
          ? {
            rowCount: pagination.total,
            paginationModel: { page: pagination.page - 1, pageSize: pagination.pageSize },
            onPaginationModelChange: (model) =>
              pagination.onPageChange(model.page + 1, model.pageSize),
          }
          : {})}
        getRowId={(row) => String(row.id ?? '')}
        onRowDoubleClick={(params) => void onOpen(params.row)}
      />
    </TableWrap>
  );
}

export default BusinessApplicationsTable;
