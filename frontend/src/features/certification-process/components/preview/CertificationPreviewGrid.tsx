import { useState } from 'react';
import type { GridColDef, GridRowIdGetter, GridValidRowModel } from '@mui/x-data-grid';
import { esES } from '@mui/x-data-grid/locales';
import { DataGrid } from '@/shared/ui/DataGrid/DataGrid';
import { Pagination } from '@/shared/ui/Pagination/Pagination';
import { t } from '@/utils/display';

export interface CertificationPreviewGridProps<Row extends GridValidRowModel> {
  rows: Row[];
  columns: GridColDef<Row>[];
  getRowId: GridRowIdGetter<Row>;
  itemLabel?: string;
  height?: number | string;
}

export function CertificationPreviewGrid<Row extends GridValidRowModel>({
  rows,
  columns,
  getRowId,
  itemLabel = 'registros',
  height = 460,
}: CertificationPreviewGridProps<Row>) {
  const [pagination, setPagination] = useState({ page: 0, pageSize: 20 });
  const localizedColumns = columns.map(column => ({
    ...column,
    valueGetter: (value: unknown) => ['status', 'criticality', 'accountType', 'type'].includes(column.field) ? t(String(value ?? '')) : value,
    getSortComparator: (direction: 'asc' | 'desc' | null | undefined) => (left: unknown, right: unknown, a: { id: string | number }, b: { id: string | number }) => {
      const x = String(left ?? '').trim(); const y = String(right ?? '').trim();
      const missingX = !x || x === '—' || x === '-'; const missingY = !y || y === '—' || y === '-';
      if (missingX !== missingY) return missingX ? 1 : -1;
      const compared = missingX ? 0 : x.localeCompare(y, 'es-AR', { sensitivity: 'base', numeric: false });
      return compared * (direction === 'desc' ? -1 : 1) || String(a.id).localeCompare(String(b.id));
    },
  }));

  return (
    <div className="w-full flex flex-col">
      <div style={{ height: typeof height === 'number' ? `${height}px` : height }} className="w-full overflow-hidden pb-1.5">
        <DataGrid<Row>
          rows={rows}
          columns={localizedColumns}
          getRowId={getRowId}
          sortingMode="client"
          paginationMode="client"
          paginationModel={pagination}
          onPaginationModelChange={setPagination}
          onSortModelChange={() => setPagination(value => ({ ...value, page: 0 }))}
          hideFooter
          rowHeight={34}
          columnHeaderHeight={30}
          size="sm"
          disableColumnFilter
          localeText={esES.components.MuiDataGrid.defaultProps.localeText}
          sx={{ border: 'none', height: '100%' }}
        />
      </div>
      <div className="border-t border-soft px-1.5 pt-0 pb-0 bg-background">
        <Pagination
          page={pagination.page + 1}
          pageSize={pagination.pageSize}
          total={rows.length}
          itemLabel={itemLabel}
          onPageChange={(page, pageSize) => setPagination({ page: page - 1, pageSize })}
        />
      </div>
    </div>
  );
}
