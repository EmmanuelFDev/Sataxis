import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import { selectItemClassName } from '@/components/ui/select';
import { cn } from '@/lib/utils';
import type { SysUserAssignedRole } from '../domain/sysUserTypes';

type SysUserAssignedRolesCellProps = {
  roles: readonly SysUserAssignedRole[];
  maxVisible?: number;
};

export function SysUserAssignedRolesCell({
  roles = [],
  maxVisible = 1,
}: SysUserAssignedRolesCellProps) {
  if (!roles) {
    return <span className="text-sm text-secondary-color">Sin datos</span>;
  }
  if (roles.length === 0) {
    return <span className="text-sm text-secondary-color">Sin roles</span>;
  }

  const visibleRoles = roles.slice(0, Math.max(1, maxVisible));
  const hasOverflow = roles.length > visibleRoles.length;

  return (
    <div className="flex min-w-0 items-center gap-0 overflow-hidden">
      <span className="min-w-0 truncate text-sm text-primary-color" title={visibleRoles[0].name || visibleRoles[0].code}>
        {visibleRoles[0].name || visibleRoles[0].code}
      </span>
      {hasOverflow && (
        <Popover>
          <PopoverTrigger asChild>
            <button
              type="button"
              className="shrink-0 text-xs px-0 font-medium cursor-pointer text-blue-600 hover:text-blue-700 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-blue-500/40"
              aria-label={`Ver todos los roles asignados (${roles.length})`}
              onClick={event => event.stopPropagation()}
            >
              ver más
            </button>
          </PopoverTrigger>
          <PopoverContent
            role="dialog"
            aria-label="Roles asignados"
            align="start"
            sideOffset={6}
            className="w-64 p-1"
            onClick={event => event.stopPropagation()}
          >
            <div className="px-2 py-1.5 text-xs font-medium text-secondary-color">
              {roles.length === 1 ? '1 rol seleccionado' : `${roles.length} roles seleccionados`}
            </div>
            <div className="max-h-64 overflow-y-auto">
              {roles.map(role => (
                <div
                  key={String(role.id)}
                  className={cn(selectItemClassName, 'min-h-8 cursor-default hover:bg-muted hover:text-foreground')}
                >
                  <span className="truncate" title={role.name || role.code}>
                    {role.name || role.code}
                  </span>
                </div>
              ))}
            </div>
          </PopoverContent>
        </Popover>
      )}
    </div>
  );
}
