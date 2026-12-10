import { useEffect, useMemo, useState } from 'react';
import type { GridValidRowModel } from '@mui/x-data-grid';
import { DataTable } from '@/shared/ui/DataTable/DataTable';
import type {
  DataTableColDef,
  DataTableRenderCellParams,
  DataTableRowGrouping,
} from '@/shared/ui/DataTable/DataTable.types';
import {
  nextColumnSort,
  SortableColumnButton,
  type ColumnSort,
} from '@/shared/ui/DataTable/SortableHeader';
import { Pagination } from '@/shared/ui/Pagination/Pagination';
import { compareOutputValues, outputColumnType } from '../domain/connectorOutputSorting';

interface ConnectorOutputTableProps {
  rows: Record<string, unknown>[];
  columns: string[];
}

interface OutputRow extends GridValidRowModel {
  originalIndex: number;
  values: Record<string, unknown>;
}

const PAGE_SIZE = 20;

function outputValue(value: unknown): string {
  if (typeof value === 'boolean') return value ? 'Sí' : 'No';
  return String(value ?? '');
}

function responsiveColumnWidth(index: number): number {
  return 460 + (index * 160);
}

export function ConnectorOutputTable({ rows, columns }: ConnectorOutputTableProps) {
  const [pagination, setPagination] = useState({ page: 1, pageSize: PAGE_SIZE });
  const [sort, setSort] = useState<ColumnSort | null>(null);
  const gridRows = useMemo<OutputRow[]>(
    () => rows.map((values, originalIndex) => ({ originalIndex, values })),
    [rows],
  );
  const sortableFields = useMemo(
    () => new Set(columns.filter(field => outputColumnType(rows, field) !== null)),
    [columns, rows],
  );
  const defaultSort = useMemo<ColumnSort | null>(() => {
    const field = columns.find(column => sortableFields.has(column));
    return field ? { field, direction: 'asc' } : null;
  }, [columns, sortableFields]);
  const validSort = sort && sortableFields.has(sort.field) ? sort : null;
  const sortedRows = useMemo(() => {
    if (!validSort) return gridRows;
    return [...gridRows].sort((left, right) =>
      compareOutputValues(
        left.values[validSort.field],
        right.values[validSort.field],
        validSort.direction === 'desc',
      ) || left.originalIndex - right.originalIndex);
  }, [gridRows, validSort]);
  const pagedRows = useMemo(() => {
    const start = (pagination.page - 1) * pagination.pageSize;
    return sortedRows.slice(start, start + pagination.pageSize);
  }, [pagination, sortedRows]);

  const tableColumns = useMemo<DataTableColDef<OutputRow>[]>(() => {
    const valueColumns = columns.map<DataTableColDef<OutputRow>>((field, index) => {
      const sortable = sortableFields.has(field);
      return {
        field,
        headerName: field,
        minWidth: 130,
        flex: 1,
        sortable,
        resizable: false,
        responsive: {
          minContainerWidth: responsiveColumnWidth(index),
          groupId: 'output-values',
          priority: index + 2,
        },
        description: sortable
          ? undefined
          : 'Sin ordenamiento: columna vacía, con objetos, listas o tipos mezclados.',
        renderHeader: () => sortable ? (
          <SortableColumnButton
            label={field}
            field={field}
            sort={validSort}
            onSort={(nextField) => {
              setSort(current => nextColumnSort(current, nextField));
              setPagination(current => ({ ...current, page: 1 }));
            }}
          />
        ) : (
          <span className="truncate text-xs font-medium text-secondary-color" title={field}>{field}</span>
        ),
        renderCell: ({ row }: DataTableRenderCellParams<OutputRow>) => (
          <div className="w-full min-w-0 whitespace-pre-wrap break-words py-2 text-sm font-normal leading-relaxed text-primary-color">
            {outputValue(row.values[field])}
          </div>
        ),
      };
    });

    const recordColumn: DataTableColDef<OutputRow> = {
      field: 'record',
      headerName: 'Datos recibidos',
      minWidth: 220,
      flex: 1.5,
      sortable: false,
      resizable: false,
      responsive: { groupId: 'identity', priority: 1 },
      renderCell: ({ row, isFieldVisible }: DataTableRenderCellParams<OutputRow>) => {
        const hiddenFields = columns.filter(field => !isFieldVisible?.(field));
        return (
          <div className="flex w-full min-w-0 flex-col gap-1.5 py-2">
            <span className="text-sm font-medium text-primary-color">Registro {row.originalIndex + 1}</span>
            {hiddenFields.map(field => (
              <div key={field} className="grid min-w-0 grid-cols-[minmax(96px,auto)_1fr] items-start gap-x-3 text-sm">
                <span className="truncate font-normal text-secondary-color" title={field}>{field}</span>
                <span className="min-w-0 whitespace-pre-wrap break-words font-normal text-primary-color">
                  {outputValue(row.values[field]) || '—'}
                </span>
              </div>
            ))}
          </div>
        );
      },
    };

    return [recordColumn, ...valueColumns];
  }, [columns, sortableFields, validSort]);

  const rowGrouping = useMemo<DataTableRowGrouping<OutputRow>>(() => ({
    getRowType: () => 'received',
    groups: [{ type: 'received', title: `Datos recibidos (${rows.length})` }],
    collapsible: false,
    hideGroupChevron: true,
    groupHeadersWithColumns: true,
  }), [rows.length]);

  useEffect(() => {
    setPagination(previous => ({ ...previous, page: 1 }));
    setSort(defaultSort);
  }, [defaultSort, rows]);

  return (
    <section className="flex min-h-0 min-w-0 flex-1 flex-col gap-2">
      <p className="shrink-0 text-sm font-normal text-secondary-color pt-2">
      </p>
      <div className="flex min-h-[220px] min-w-0 flex-1 flex-col overflow-hidden">
        <DataTable<OutputRow>
          size="sm"
          rows={pagedRows}
          columns={tableColumns}
          getRowId={row => row.originalIndex}
          rowGrouping={rowGrouping}
          groupHeadersWithColumns
          rowHeight="auto"
          rowDividers
          disableHorizontalScroll
          getRowClassName={() => '!cursor-default'}
          className="min-h-0 min-w-0 flex-1 !rounded-none !border-0 !bg-transparent"
        />
      </div>
      <div className="ml-auto flex h-10 w-fit shrink-0 items-center">
        <Pagination
          page={pagination.page}
          pageSize={pagination.pageSize}
          total={rows.length}
          itemLabel="registros de muestra"
          minimal
          onPageChange={(page, pageSize) => setPagination({ page, pageSize })}
        />
      </div>
    </section>
  );
}
