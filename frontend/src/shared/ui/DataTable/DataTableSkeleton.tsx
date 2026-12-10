import { Skeleton } from '@/components/ui/skeleton';
import { cn } from '@/lib/utils';
import type { GridColDef, GridValidRowModel } from '@mui/x-data-grid';

interface DataTableSkeletonProps<T extends GridValidRowModel> {
  columns: GridColDef<T>[];
  gridTemplateColumns: string;
  rowHeight: number;
  rowCount?: number;
  rowDividers?: boolean;
}

const SKELETON_WIDTHS = ['w-3/5', 'w-4/5', 'w-1/2', 'w-2/3'] as const;

export function DataTableSkeleton<T extends GridValidRowModel>({
  columns,
  gridTemplateColumns,
  rowHeight,
  rowCount = 8,
  rowDividers = false,
}: DataTableSkeletonProps<T>) {
  return (
    <div role="status" aria-label="Cargando datos" className="w-full" data-testid="data-table-skeleton">
      <span className="sr-only">Cargando datos...</span>
      {Array.from({ length: rowCount }, (_, rowIndex) => (
        <div
          key={rowIndex}
          aria-hidden="true"
          className="relative w-full"
          style={{
            display: 'grid',
            gridTemplateColumns,
            minHeight: `${rowHeight}px`,
            height: `${rowHeight}px`,
          }}
        >
          {columns.map((column, columnIndex) => {
            const isCompactCell = column.field === '__selection__' || column.field === 'actions';
            const widthClass = SKELETON_WIDTHS[(rowIndex + columnIndex) % SKELETON_WIDTHS.length];

            return (
              <div
                key={column.field}
                className={cn(
                  'h-full flex items-center overflow-hidden px-3',
                  isCompactCell && 'justify-center'
                )}
              >
                <Skeleton
                  className={cn(
                    'h-3.5 max-w-full rounded-sm',
                    isCompactCell ? 'h-4 w-4 rounded-full' : widthClass
                  )}
                />
              </div>
            );
          })}
          {rowDividers && (
            <div
              aria-hidden="true"
              className="absolute bottom-0 inset-x-2.5 h-px pointer-events-none bg-gradient-to-r from-transparent via-border-soft to-transparent"
            />
          )}
        </div>
      ))}
    </div>
  );
}
