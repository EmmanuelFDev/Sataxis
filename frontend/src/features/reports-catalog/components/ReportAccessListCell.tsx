import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import { selectItemClassName } from '@/components/ui/select';
import { cn } from '@/lib/utils';

type ReportAccessListCellProps = {
  value: unknown;
  kind: 'roles' | 'permisos';
};

export function parseReportAccessList(value: unknown): string[] {
  const rawValues = Array.isArray(value) ? value : String(value ?? '').split(/,|\u001F/);
  return rawValues
    .map(item => String(item).trim())
    .filter(item => item.length > 0 && item !== '—' && item !== '-')
    .filter((item, index, items) => items.findIndex(candidate => candidate.toLocaleLowerCase('es-AR') === item.toLocaleLowerCase('es-AR')) === index);
}

export function ReportAccessListCell({ value, kind }: ReportAccessListCellProps) {
  const items = parseReportAccessList(value);
  const singular = kind === 'roles' ? 'Rol Técnico' : 'Permiso Técnico';
  const plural = kind === 'roles' ? 'Roles Técnicos' : 'Permisos Técnicos';

  if (items.length === 0) {
    return <span className="text-sm font-normal text-secondary-color">-</span>;
  }

  const firstItem = items[0];
  const hasOverflow = items.length > 1;

  return (
    <div className="flex min-w-0 items-center gap-1 overflow-hidden">
      <span className="min-w-0 truncate text-sm font-bold text-primary-color" title={firstItem}>
        {firstItem}
      </span>
      {hasOverflow && (
        <Popover>
            <PopoverTrigger asChild>
              <span
                role="button"
                tabIndex={0}
                className="shrink-0 cursor-pointer text-xs font-medium text-secondary-color hover:text-primary-color focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-current/30"
                aria-label={`Ver ${plural.toLocaleLowerCase('es-AR')} (${items.length})`}
                onClick={event => event.stopPropagation()}
                onKeyDown={event => {
                  event.stopPropagation();
                  if (event.key === 'Enter' || event.key === ' ') {
                    event.preventDefault();
                    event.currentTarget.click();
                  }
                }}
              >
                y {items.length - 1} más
              </span>
            </PopoverTrigger>
            <PopoverContent
              role="dialog"
              aria-label={plural}
              align="start"
              sideOffset={6}
              className="w-72 p-1"
              onClick={event => event.stopPropagation()}
            >
              <div className="px-2 py-1.5 text-xs font-medium text-secondary-color">
                {items.length} {items.length === 1 ? singular : plural}
              </div>
              <div className="max-h-64 overflow-y-auto">
                {items.map(item => (
                  <div
                    key={item}
                    className={cn(selectItemClassName, 'min-h-8 cursor-default hover:bg-muted hover:text-foreground')}
                  >
                    <span className="whitespace-normal break-words" title={item}>{item}</span>
                  </div>
                ))}
              </div>
            </PopoverContent>
        </Popover>
      )}
    </div>
  );
}
