import React from 'react';
import type { GridValidRowModel, GridColDef } from '@mui/x-data-grid';
import { ChevronRight } from 'lucide-react';
import { AnimatePresence, motion, type Transition } from 'framer-motion';
import { cn } from '@/lib/utils';
import { type DataTableColDef, horizontalTransformTemplate } from './DataTable';
import { DATA_TABLE_GROUP_BACKGROUNDS } from './dataTableGroupBackgrounds';

export interface DataTableGroupColumnsHeaderProps<T extends GridValidRowModel = GridValidRowModel> {
  group: {
    type: string;
    title: React.ReactNode;
    icon?: React.ReactNode;
    backgroundClassName?: string;
    rows: readonly T[];
  };
  effectiveColumns: (GridColDef<T> | DataTableColDef<T>)[];
  gridTemplateColumns: string;
  columnHeaderHeight?: number;
  isCollapsed: boolean;
  collapsible: boolean;
  showCount?: boolean;
  hideGroupChevron?: boolean;
  onToggle: () => void;
  testId?: string;
  animated?: boolean;
  columnTransition?: Transition;
}

export function DataTableGroupColumnsHeader<T extends GridValidRowModel = GridValidRowModel>({
  group,
  effectiveColumns,
  gridTemplateColumns,
  columnHeaderHeight = 36,
  isCollapsed,
  collapsible,
  showCount,
  hideGroupChevron,
  onToggle,
  testId,
  animated = false,
  columnTransition,
}: DataTableGroupColumnsHeaderProps<T>) {
  const firstContentColIdx = effectiveColumns.findIndex((c) => c.field !== '__selection__');
  const targetFirstColIdx = firstContentColIdx >= 0 ? firstContentColIdx : 0;

  const renderedColumns = effectiveColumns.map((col, colIdx) => {
    const isFirstCol = colIdx === targetFirstColIdx;
    const isActions = col.field === 'actions';
    const isSelection = col.field === '__selection__';

    const buttonContent = (
      <button
        type="button"
        aria-expanded={collapsible ? !isCollapsed : undefined}
        aria-disabled={!collapsible}
        onClick={() => collapsible && onToggle()}
        className={cn(
          'inline-flex items-center gap-2 w-fit h-fit text-left text-primary-color select-none !bg-transparent !p-0 !border-0',
          collapsible ? 'cursor-pointer' : 'cursor-default'
        )}
      >
        {collapsible && !hideGroupChevron && (
          <ChevronRight
            aria-hidden="true"
            className={cn(
              'size-3.5 shrink-0 text-black transition-[transform,opacity] duration-150 dark:text-white',
              isCollapsed && 'opacity-100',
              !isCollapsed && 'rotate-90 opacity-35 group-hover:opacity-100'
            )}
          />
        )}
        {group.icon && (
          <span className="inline-flex size-4 shrink-0 items-center justify-center" aria-hidden="true">
            {group.icon}
          </span>
        )}
        <span className="min-w-0 truncate text-xs font-semibold">
          {group.title}
        </span>
        {showCount && (
          <span className="shrink-0 text-[11px] font-medium tabular-nums text-secondary-color bg-neutral-200/70 dark:bg-neutral-700/60 px-1.5 py-0.2 rounded-full">
            {group.rows.length}
          </span>
        )}
      </button>
    );

    if (isFirstCol) {
      if (animated) {
        return (
          <motion.div
            key={col.field}
            data-field={col.field}
            layout="position"
            transformTemplate={horizontalTransformTemplate}
            initial={{ opacity: 0 }}
            animate={{ opacity: 1 }}
            exit={{
              opacity: 0,
              pointerEvents: 'none',
              transition: { duration: 0.2, ease: 'easeOut' },
            }}
            transition={columnTransition ?? { layout: { duration: 0.28, ease: [0.16, 1, 0.3, 1] }, opacity: { duration: 0.22, ease: 'easeOut' } }}
            className="h-full flex items-center px-3 overflow-hidden box-border cursor-default"
          >
            {buttonContent}
          </motion.div>
        );
      }

      return (
        <div
          key={col.field}
          data-field={col.field}
          className="h-full flex items-center px-3 overflow-hidden box-border cursor-default"
        >
          {buttonContent}
        </div>
      );
    }

    const colContent = col.renderHeader ? (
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

    if (animated) {
      return (
        <motion.div
          key={col.field}
          data-field={col.field}
          layout="position"
          transformTemplate={horizontalTransformTemplate}
          initial={{ opacity: 0 }}
          animate={{ opacity: 1 }}
          exit={{
            opacity: 0,
            pointerEvents: 'none',
            transition: { duration: 0.2, ease: 'easeOut' },
          }}
          transition={columnTransition ?? { layout: { duration: 0.28, ease: [0.16, 1, 0.3, 1] }, opacity: { duration: 0.22, ease: 'easeOut' } }}
          className={cn(
            'h-full flex items-center overflow-hidden box-border text-xs font-medium text-secondary-color',
            !isSelection && 'px-2',
            (isActions || isSelection) && 'overflow-visible justify-center'
          )}
        >
          {colContent}
        </motion.div>
      );
    }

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
      data-testid={testId}
      className={cn(
        'group sticky top-0 z-[55] mx-0 my-0.5 w-full shrink-0 overflow-hidden rounded-lg transition-colors select-none',
        group.backgroundClassName ?? DATA_TABLE_GROUP_BACKGROUNDS.default
      )}
      style={{
        display: 'grid',
        gridTemplateColumns,
        minHeight: `${columnHeaderHeight}px`,
        height: `${columnHeaderHeight}px`,
      }}
    >
      {animated ? (
        <AnimatePresence initial={false} mode="popLayout">
          {renderedColumns}
        </AnimatePresence>
      ) : (
        renderedColumns
      )}
    </div>
  );
}
