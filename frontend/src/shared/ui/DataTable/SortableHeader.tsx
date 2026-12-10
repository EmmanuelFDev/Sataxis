import { ArrowDown, ArrowUp, ArrowUpDown, MoreHorizontal } from 'lucide-react';
import { cn } from '@/lib/utils';
import type { ReactNode } from 'react';
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuTrigger,
} from '@/components/ui/dropdown-menu';

export type ColumnSort = { field: string; direction: 'asc' | 'desc' };

export function nextColumnSort(current: ColumnSort | null, field: string): ColumnSort {
  if (current?.field !== field) return { field, direction: 'asc' };
  return current.direction === 'asc' ? { field, direction: 'desc' } : { field, direction: 'asc' };
}

export interface SortableColumnProps {
  label: ReactNode;
  field: string;
  sort?: ColumnSort | null;
  onSort?: (field: string) => void;
  canClear?: boolean;
  className?: string;
  align?: 'left' | 'center' | 'right';
  menuActions?: SortableColumnMenuAction[];
}

export interface SortableColumnMenuAction {
  id: string;
  label: ReactNode;
  icon?: ReactNode;
  disabled?: boolean;
  onSelect: () => void;
}

/**
 * Indicador visual de ordenamiento de columna.
 * Solo visible permanentemente cuando la columna tiene orden activo (asc/desc).
 * Si no está ordenada, el ícono permanece oculto y solo se muestra en hover.
 */
function SortIndicator({ direction }: { direction: 'asc' | 'desc' | null }) {
  if (direction === 'asc') {
    return <ArrowUp className="w-3.5 h-3.5 shrink-0 text-current" aria-hidden="true" />;
  }

  if (direction === 'desc') {
    return <ArrowDown className="w-3.5 h-3.5 shrink-0 text-current" aria-hidden="true" />;
  }

  return (
    <ArrowUpDown
      className="w-3.5 h-3.5 shrink-0 text-current opacity-0 group-hover:opacity-100 transition-opacity duration-150"
      aria-hidden="true"
    />
  );
}

/**
 * Botón interactivo de encabezado de columna ordenable.
 */
export function SortableColumnButton({
  label,
  field,
  sort,
  onSort,
  canClear = false,
  className,
  align = 'left',
  menuActions = [],
}: SortableColumnProps) {
  const isSorted = sort?.field === field;
  const direction = isSorted ? sort.direction : null;

  const labelString = typeof label === 'string' ? label : field;

  const actionTitle = direction === 'desc' && canClear
    ? `Quitar orden de ${labelString}`
    : `Ordenar ${labelString}`;

  return (
    <div className={cn(
      'group/column flex min-w-0 max-w-full items-center gap-1',
      align === 'center' && 'relative w-full justify-center',
      align === 'right' && 'w-full justify-end',
      className,
    )}>
      {onSort ? (
        <button
          type="button"
          aria-label={actionTitle}
          title={actionTitle}
          onClick={() => onSort(field)}
          className={cn(
            'group inline-flex min-w-0 max-w-full items-center gap-1.5 border-0 bg-transparent p-0 text-left text-primary-color outline-none select-none cursor-pointer focus:outline-none',
            align === 'center' && 'relative w-full justify-center text-center',
            align === 'right' && 'w-full justify-end text-right',
          )}
        >
          <span className="MuiDataGrid-columnHeaderTitle truncate">{label}</span>
          <span className={cn(
            'inline-flex shrink-0',
            align === 'center' && menuActions.length > 0 && 'absolute right-6',
            align === 'center' && menuActions.length === 0 && 'absolute right-0',
          )}>
            <SortIndicator direction={direction} />
          </span>
        </button>
      ) : (
        <span className="MuiDataGrid-columnHeaderTitle min-w-0 truncate text-primary-color">
          {label}
        </span>
      )}

      {menuActions.length > 0 && (
        <DropdownMenu>
          <DropdownMenuTrigger asChild>
            <button
              type="button"
              aria-label={`Opciones de la columna ${labelString}`}
              title={`Opciones de la columna ${labelString}`}
              onClick={event => event.stopPropagation()}
              onPointerDown={event => event.stopPropagation()}
              className={cn(
                'inline-flex size-5 shrink-0 items-center justify-center rounded-md border-0 bg-transparent p-0 text-secondary-color opacity-0 outline-none transition-[opacity,color,background-color] hover:bg-muted hover:text-primary-color group-hover/column:opacity-100 focus:opacity-100 focus:outline-none data-[state=open]:opacity-100',
                align === 'center' && 'absolute right-0',
              )}
            >
              <MoreHorizontal className="size-3.5" aria-hidden="true" />
            </button>
          </DropdownMenuTrigger>
          <DropdownMenuContent
            align="start"
            className="min-w-44"
            onClick={event => event.stopPropagation()}
          >
            {menuActions.map(action => (
              <DropdownMenuItem
                key={action.id}
                disabled={action.disabled}
                onSelect={action.onSelect}
                className="gap-2"
              >
                {action.icon && <span className="shrink-0 text-secondary-color">{action.icon}</span>}
                <span>{action.label}</span>
              </DropdownMenuItem>
            ))}
          </DropdownMenuContent>
        </DropdownMenu>
      )}
    </div>
  );
}

/**
 * Encabezado <th> para tablas HTML estándar.
 */
export function SortableHeader(props: SortableColumnProps) {
  const isSorted = props.sort?.field === props.field;
  const direction = isSorted ? props.sort!.direction : null;
  const ariaSort = direction === 'asc' ? 'ascending' : direction === 'desc' ? 'descending' : 'none';

  return (
    <th
      scope="col"
      aria-sort={ariaSort}
      className={cn('text-left font-medium text-xs text-secondary-color', props.className)}
    >
      <SortableColumnButton {...props} />
    </th>
  );
}
