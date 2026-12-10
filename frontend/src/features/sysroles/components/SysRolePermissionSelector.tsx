import { ChevronDown } from 'lucide-react';
import { Checkbox } from '@/components/ui/checkbox';
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import { selectItemClassName } from '@/components/ui/select';
import { cn } from '@/lib/utils';
import { useEffect, useRef, useState } from 'react';
import { permissionActions, type SysMenuPermission, type SysRoleAction } from '../sysRolesModel';

type SysRolePermissionSelectorProps = {
  label: string;
  permission: SysMenuPermission;
  readonly: boolean;
  onChange: (action: SysRoleAction, value: boolean) => void;
};

export function SysRolePermissionSelector({
  label,
  permission,
  readonly,
  onChange,
}: SysRolePermissionSelectorProps) {
  const summary = permissionSummary(permission);
  const [open, setOpen] = useState(false);
  const triggerRef = useRef<HTMLButtonElement>(null);
  const contentRef = useRef<HTMLDivElement>(null);
  const actions = permissionActions();
  const allSelected = actions.every(action => permission[action]);
  const someSelected = actions.some(action => permission[action]);

  useEffect(() => {
    if (!open) return;

    const closeOnScroll = () => setOpen(false);
    const closeOnPointerDownOutside = (event: PointerEvent) => {
      const target = event.target as Node | null;
      if (!target) return;
      if (triggerRef.current?.contains(target) || contentRef.current?.contains(target)) return;
      setOpen(false);
    };
    window.addEventListener('scroll', closeOnScroll, true);
    window.addEventListener('pointerdown', closeOnPointerDownOutside, true);
    return () => {
      window.removeEventListener('scroll', closeOnScroll, true);
      window.removeEventListener('pointerdown', closeOnPointerDownOutside, true);
    };
  }, [open]);

  return (
    <Popover open={open} onOpenChange={setOpen}>
      <PopoverTrigger asChild>
        <button
          ref={triggerRef}
          type="button"
          disabled={readonly}
          className="flex h-9 w-full min-w-0 items-center justify-between gap-1.5 !rounded-md !border !border-solid border-input-border-soft !bg-white py-2 pr-2 pl-2.5 text-sm font-normal text-primary-color whitespace-nowrap outline-none transition-[color,box-shadow] focus-visible:border-input-border-soft focus-visible:ring-2 focus-visible:ring-[var(--input-focus-border)] data-[state=open]:border-[var(--input-focus-border)] disabled:cursor-default disabled:opacity-50"
          aria-label={`Permisos de ${label}: ${summary}`}
          onClick={event => event.stopPropagation()}
        >
          <span className="truncate">{summary}</span>
          <ChevronDown className="pointer-events-none size-4 shrink-0 text-muted-foreground opacity-50" aria-hidden="true" />
        </button>
      </PopoverTrigger>
      <PopoverContent
        ref={contentRef}
        role="dialog"
        aria-label={`Permisos de ${label}`}
        align="end"
        sideOffset={6}
        className="w-[230px] rounded-xl border-soft bg-popover p-1.5 shadow-sm"
        onClick={event => event.stopPropagation()}
      >
        {actions.length > 1 && (
          <>
            <label className={cn(selectItemClassName, 'min-h-9 cursor-pointer text-sm font-medium hover:bg-muted hover:text-foreground')}>
              <span>Seleccionar todo</span>
              <Checkbox
                checked={allSelected}
                indeterminate={!allSelected && someSelected}
                disabled={readonly}
                onCheckedChange={() => actions.forEach(action => onChange(action, !allSelected))}
              />
            </label>
            <div className="mx-1 my-1 border-t border-soft" />
          </>
        )}
        {actions.map(action => (
          <label
            key={action}
            className={cn(selectItemClassName, 'min-h-9 cursor-pointer text-sm font-normal hover:bg-muted hover:text-foreground')}
          >
            <span>{ACTION_LABELS[action]}</span>
            <Checkbox
              checked={permission[action] === true}
              disabled={readonly}
              onCheckedChange={checked => onChange(action, checked)}
            />
          </label>
        ))}
      </PopoverContent>
    </Popover>
  );
}

export function permissionSummary(permission: SysMenuPermission) {
  const actions = permissionActions();
  const enabledCount = actions.filter(action => permission[action]).length;
  if (enabledCount === 0) return 'Sin permisos';
  if (permission.view && enabledCount === 1) return 'Solo lectura';
  if (enabledCount === actions.length) return 'Gestión completa';
  return `${enabledCount} de ${actions.length} permisos`;
}

const ACTION_LABELS: Record<SysRoleAction, string> = {
  view: 'Ver',
  create: 'Agregar',
  edit: 'Editar',
  delete: 'Borrar',
};
