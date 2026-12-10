import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import { selectItemClassName } from '@/components/ui/select';
import { cn } from '@/lib/utils';
import { parseReportAccessList } from './ReportAccessListCell';

type ReportAccessSummaryCellProps = {
  rolesValue: unknown;
  permissionsValue: unknown;
  state: 'esperados' | 'observados';
};

type AccessSection = {
  key: 'roles' | 'permisos';
  singular: string;
  plural: string;
  items: string[];
  visibleItems: string[];
  hasOverflow: boolean;
};

export function previewReportAccessItems(value: unknown) {
  const items = parseReportAccessList(value);
  return {
    items,
    visibleItems: items.slice(0, 1),
    hasOverflow: items.length > 1,
  };
}

function accessSections(rolesValue: unknown, permissionsValue: unknown): AccessSection[] {
  const roles = previewReportAccessItems(rolesValue);
  const permissions = previewReportAccessItems(permissionsValue);
  return [
    {
      key: 'roles',
      singular: 'Rol Técnico',
      plural: 'Roles Técnicos',
      ...roles,
    },
    {
      key: 'permisos',
      singular: 'Permiso Técnico',
      plural: 'Permisos Técnicos',
      ...permissions,
    },
  ];
}

export function ReportAccessSummaryCell({ rolesValue, permissionsValue, state }: ReportAccessSummaryCellProps) {
  const sections = accessSections(rolesValue, permissionsValue);
  const populatedSections = sections.filter(section => section.items.length > 0);
  const total = sections.reduce((sum, section) => sum + section.items.length, 0);

  if (total === 0) {
    return <span className="text-sm font-normal text-secondary-color">-</span>;
  }

  return (
    <div className="flex min-w-0 w-full flex-col justify-center gap-0 overflow-hidden py-0.5">
      {populatedSections.map(section => (
        <div key={section.key} className="flex min-h-4 min-w-0 items-center gap-1 overflow-hidden leading-4">
          <span className="shrink-0 text-[11px] font-medium leading-4 text-secondary-color">
            {section.key === 'roles' ? 'Rol:' : 'Permiso:'}
          </span>
          <span
            className="min-w-0 truncate text-sm font-bold leading-4 text-primary-color"
            title={section.visibleItems.join(', ')}
          >
            {section.visibleItems.join(', ')}
          </span>
          {section.hasOverflow && (
            <Popover>
                <PopoverTrigger asChild>
                  <span
                    role="button"
                    tabIndex={0}
                    className="shrink-0 cursor-pointer text-xs font-medium leading-4 text-secondary-color hover:text-primary-color focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-current/30"
                    aria-label={`Ver ${section.plural.toLocaleLowerCase('es-AR')} ${state} (${section.items.length})`}
                    onClick={event => event.stopPropagation()}
                    onKeyDown={event => {
                      event.stopPropagation();
                      if (event.key === 'Enter' || event.key === ' ') {
                        event.preventDefault();
                        event.currentTarget.click();
                      }
                    }}
                  >
                    y {section.items.length - section.visibleItems.length} más
                  </span>
                </PopoverTrigger>
                <PopoverContent
                  role="dialog"
                  aria-label={`${section.plural} ${state}`}
                  align="start"
                  sideOffset={6}
                  className="w-80 p-1"
                  onClick={event => event.stopPropagation()}
                >
                  <div className="px-2 py-1.5 text-xs font-medium text-secondary-color">
                    {section.items.length} {section.items.length === 1 ? section.singular : section.plural}
                  </div>
                  <div className="max-h-72 overflow-y-auto">
                    {section.items.map(item => (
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
      ))}
    </div>
  );
}
