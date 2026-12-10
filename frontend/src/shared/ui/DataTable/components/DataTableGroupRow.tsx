import type { GridColDef, GridValidRowModel } from '@mui/x-data-grid';
import { ChevronRight } from 'lucide-react';
import React from 'react';
import { cn } from '@/lib/utils';
import { DEFAULT_GROUP_HEADER_HEIGHT } from '../DataTable.constants';
import type { DataTableColDef, VisibleGroupRow } from '../DataTable.types';
import { DATA_TABLE_GROUP_BACKGROUNDS } from '../dataTableGroupBackgrounds';

export interface DataTableGroupRowProps<T extends GridValidRowModel = GridValidRowModel> {
  groupRow: VisibleGroupRow<T>;
  columns: (GridColDef<T> | DataTableColDef<T>)[];
  gridTemplateColumns: string;
  columnHeaderHeight?: number;
  withTableHeaders?: boolean;
  firstContentColIndex?: number;
  onToggleGroup?: (groupType: string) => void;
  sticky?: boolean;
  stickyTop?: number;
  style?: React.CSSProperties;
  'data-index'?: number;
}

export const DataTableGroupRow = React.memo(function DataTableGroupRow<T extends GridValidRowModel>({
  groupRow,
  columns,
  gridTemplateColumns,
  columnHeaderHeight = DEFAULT_GROUP_HEADER_HEIGHT,
  withTableHeaders = false,
  firstContentColIndex = 0,
  onToggleGroup,
  sticky = true,
  stickyTop = 0,
  style,
  'data-index': dataIndex,
}: DataTableGroupRowProps<T>) {
  const {
    groupType,
    title,
    icon,
    backgroundClassName,
    collapsed,
    collapsible,
    showCount,
    hideGroupChevron,
    rowCount,
  } = groupRow;

  if (withTableHeaders) {
    const renderedColumns = columns.map((col, colIdx) => {
      const isFirstCol = colIdx === firstContentColIndex;
      const isActions = col.field === 'actions';
      const isSelection = col.field === '__selection__';

      if (isFirstCol) {
        return (
          <div
            key={col.field}
            data-field={col.field}
            className="h-full flex items-center px-3 overflow-hidden box-border cursor-default"
          >
            <button
              type="button"
              aria-expanded={collapsible ? !collapsed : undefined}
              aria-disabled={!collapsible}
              onClick={() => collapsible && onToggleGroup?.(groupType)}
              className={cn(
                'inline-flex items-center gap-2 w-fit h-fit text-left text-primary-color select-none !bg-transparent !p-0 !border-0 leading-none',
                collapsible ? 'cursor-pointer' : 'cursor-default'
              )}
            >
              {collapsible && !hideGroupChevron && (
                <ChevronRight
                  aria-hidden="true"
                  className={cn(
                    'size-3.5 shrink-0 text-black transition-transform duration-150 dark:text-white',
                    collapsed && 'opacity-100',
                    !collapsed && 'rotate-90 opacity-35 group-hover:opacity-100'
                  )}
                />
              )}
              {icon && (
                <span className="inline-flex size-3.5 shrink-0 items-center justify-center" aria-hidden="true">
                  {icon}
                </span>
              )}
              <span className="inline-flex h-3.5 items-center min-w-0">
                <span className="truncate text-xs font-semibold">
                  {title}
                </span>
              </span>
              {showCount && (
                <span className="inline-flex h-3.5 items-center shrink-0 text-[11px] font-normal tabular-nums text-secondary-color">
                  ({rowCount})
                </span>
              )}
            </button>
          </div>
        );
      }

      const dataTableColumn = col as DataTableColDef<T>;
      const colContent = dataTableColumn.renderGroupHeader ? (
        dataTableColumn.renderGroupHeader({ groupRow })
      ) : col.renderHeader ? (
        <div className="w-full h-full flex items-center justify-start">
          {col.renderHeader({
            colDef: col,
            field: col.field,
            headerName: col.headerName ?? col.field,
          } as any)}
        </div>
      ) : (
        <div className="truncate flex-1 min-w-0 text-secondary-color text-xs font-medium">
          {col.headerName ?? col.field}
        </div>
      );

      return (
        <div
          key={col.field}
          data-field={col.field}
          className={cn(
            'h-full flex items-center overflow-hidden box-border text-xs font-medium text-secondary-color',
            !isSelection && 'px-2',
            (isActions || isSelection) && 'overflow-visible justify-center'
          )}
        >
          {colContent}
        </div>
      );
    });

    return (
      <div
        data-index={dataIndex}
        data-testid={`data-table-group-${groupType}`}
        data-sticky={sticky ? 'true' : undefined}
        className={cn(
          'group mx-0 my-0.5 w-full min-w-full shrink-0 overflow-hidden rounded-lg transition-colors select-none',
          sticky && 'sticky z-[55]',
          backgroundClassName ?? DATA_TABLE_GROUP_BACKGROUNDS.default
        )}
        style={{
          ...style,
          ...(sticky ? { position: 'sticky', top: stickyTop, zIndex: 55 } : undefined),
          display: 'grid',
          gridTemplateColumns,
          minHeight: `${columnHeaderHeight}px`,
          height: `${columnHeaderHeight}px`,
          width: '100%',
          minWidth: '100%',
        }}
      >
        {renderedColumns}
      </div>
    );
  }

  // Modo banner estándar
  return (
    <div
      data-index={dataIndex}
      data-testid={`data-table-group-${groupType}`}
      data-sticky={sticky ? 'true' : undefined}
      className={cn(
        'group mx-0 mb-0.5 min-h-9 w-full min-w-full shrink-0 overflow-hidden rounded-lg transition-colors cursor-default px-3 flex items-center',
        sticky && 'sticky z-[55]',
        backgroundClassName ?? DATA_TABLE_GROUP_BACKGROUNDS.default
      )}
      style={{
        ...style,
        ...(sticky ? { position: 'sticky', top: stickyTop, zIndex: 55 } : undefined),
        width: '100%',
        minWidth: '100%',
      }}
    >
      <button
        type="button"
        aria-expanded={collapsible ? !collapsed : undefined}
        aria-disabled={!collapsible}
        onClick={() => collapsible && onToggleGroup?.(groupType)}
        className={cn(
          'inline-flex items-center gap-2 w-fit h-fit !rounded-none !bg-transparent !p-0 text-left text-primary-color select-none leading-none',
          collapsible ? 'cursor-pointer' : 'cursor-default'
        )}
      >
        {collapsible && !hideGroupChevron && (
          <ChevronRight
            aria-hidden="true"
            className={cn(
              'size-3.5 shrink-0 text-black transition-transform duration-150 dark:text-white',
              collapsed && 'opacity-100',
              !collapsed && 'rotate-90 opacity-35 group-hover:opacity-100'
            )}
          />
        )}
        {icon && (
          <span className="inline-flex size-3.5 shrink-0 items-center justify-center" aria-hidden="true">
            {icon}
          </span>
        )}
        <span className="inline-flex h-3.5 items-center min-w-0">
          <span className="truncate text-xs font-semibold">
            {title}
          </span>
        </span>
        {showCount && (
          <span className="inline-flex h-3.5 items-center shrink-0 text-[11px] font-normal tabular-nums text-secondary-color">
            ({rowCount})
          </span>
        )}
      </button>
    </div>
  );
}) as <T extends GridValidRowModel>(props: DataTableGroupRowProps<T>) => React.ReactElement | null;
