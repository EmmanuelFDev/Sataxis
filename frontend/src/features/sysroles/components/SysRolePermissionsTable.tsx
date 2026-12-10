import { useMemo, useState } from 'react';
import { ChevronRight } from 'lucide-react';
import { cn } from '@/lib/utils';
import { EmptyState } from '@/shared/ui/EmptyState/EmptyState';
import { FormLayout } from '@/shared/ui/FormLayout';
import { SelectorActionLabel } from '@/shared/ui/ItemListSelector/ListSelector';
import { CheckboxIndicator } from '@/shared/ui/ItemListSelector/SelectionIndicators';
import { permissionActions, type SysMenuOption, type SysMenuPermission, type SysRoleAction } from '../sysRolesModel';
import { SysRolePermissionSelector } from './SysRolePermissionSelector';

export type { SysMenuOption, SysMenuPermission } from '../sysRolesModel';

export type SysMenuDisplayMode = 'compact' | 'expanded';
export type SysMenuViewFilter = 'all' | 'selected' | 'available';

const ACTION_LABELS: Record<SysRoleAction, string> = {
  view: 'Ver',
  create: 'Agregar',
  edit: 'Editar',
  delete: 'Borrar',
};

type PermissionRow = SysMenuOption & SysMenuPermission;

export interface SysRolePermissionsTableProps {
  options: SysMenuOption[];
  permissions: SysMenuPermission[];
  readonly: boolean;
  viewFilter?: SysMenuViewFilter;
  displayMode?: SysMenuDisplayMode;
  hasSearch?: boolean;
  onChange: (menuKey: string, action: SysRoleAction, value: boolean) => void;
}

function normalizedGroup(group: string) {
  return group.trim() || 'Sin grupo';
}

export function SysRolePermissionsTable({
  options,
  permissions,
  readonly,
  viewFilter = 'all',
  displayMode = 'compact',
  hasSearch = false,
  onChange,
}: SysRolePermissionsTableProps) {
  const [expandedRows, setExpandedRows] = useState<Record<string, boolean>>({});
  const actions = permissionActions();
  const isExpandedMode = displayMode === 'expanded';

  const groupedRows = useMemo(() => {
    const byKey = new Map(permissions.map(item => [item.menuKey, item]));
    const groups = new Map<string, (PermissionRow & { visibleActions: SysRoleAction[] })[]>();

    for (const option of options) {
      const resolved: PermissionRow = {
        ...option,
        ...(byKey.get(option.key) ?? { menuKey: option.key, view: false, create: false, edit: false, delete: false }),
      };
      const visibleActions = actions.filter(action => {
        const checked = resolved[action] === true;
        if (viewFilter === 'selected') return checked;
        if (viewFilter === 'available') return !checked;
        return true;
      });
      if (visibleActions.length === 0) continue;
      const groupName = normalizedGroup(option.group);
      const list = groups.get(groupName) ?? [];
      list.push({ ...resolved, visibleActions });
      groups.set(groupName, list);
    }

    return [...groups.entries()].map(([group, rows]) => ({
      group,
      rows: [...rows].sort((left, right) =>
        left.label.localeCompare(right.label, 'es', { sensitivity: 'base' }) || left.key.localeCompare(right.key)),
    }));
  }, [actions, options, permissions, viewFilter]);

  const toggleAllRowActions = (row: PermissionRow, shouldSelect: boolean) => {
    if (readonly) return;
    actions.forEach(action => onChange(row.menuKey, action, shouldSelect));
  };

  return (
    <div
      className={cn(
        'min-h-0 flex-1 overflow-y-auto overscroll-contain sataxis-custom-scrollbar [scrollbar-gutter:stable]',
        isExpandedMode
          ? 'pr-1.5'
          : 'rounded-2xl border border-slate-200/80 bg-slate-50/50 p-2 shadow-inner',
      )}
      role="region"
      aria-label="Lista de opciones de menú"
      tabIndex={0}
    >
      {groupedRows.length === 0 ? (
        <div role="status" className="flex h-full min-h-full items-center justify-center">
          <EmptyState
            title="Sin coincidencias"
            description="No hay opciones de menú que coincidan con los filtros."
            size="sm"
          />
        </div>
      ) : isExpandedMode ? (
        <div className="space-y-5 pb-2">
          {groupedRows.map(({ group, rows }) => (
            <div key={group} className="space-y-3">
              <div className="border-b border-soft px-0.5 pb-1.5 text-sm font-bold text-primary-color">
                {group}
              </div>
              <div className="space-y-3">
                {rows.map(row => {
                  const assigned = actions.filter(action => row[action] === true).length;
                  const allSelected = assigned === actions.length;
                  return (
                    <div key={row.menuKey} className="flex min-w-0 flex-col gap-1.5">
                      <div className="flex min-h-[26px] items-center justify-between gap-2 px-0.5">
                        <div className="flex min-w-0 items-baseline gap-1.5">
                          <span className="m-0 truncate text-[13px] font-medium leading-none text-primary-color">
                            {row.label}
                          </span>
                          <span className="shrink-0 text-xs font-medium tabular-nums text-placeholder-color">
                            {assigned} de {actions.length}
                          </span>
                        </div>
                        {!readonly && (
                          <button
                            type="button"
                            className="cursor-pointer font-normal text-placeholder-color transition-colors hover:text-slate-700"
                            onClick={() => toggleAllRowActions(row, !allSelected)}
                          >
                            <SelectorActionLabel>{allSelected ? 'Quitar todo' : 'Seleccionar todo'}</SelectorActionLabel>
                          </button>
                        )}
                      </div>

                      <fieldset
                        className="min-w-0 rounded-2xl border border-slate-200/80 bg-slate-50/50 p-2 shadow-inner"
                        disabled={readonly}
                      >
                        <legend className="sr-only">{row.label}</legend>
                        <div className="grid gap-1.5 sm:grid-cols-2">
                          {row.visibleActions.map(action => {
                            const isChecked = row[action] === true;
                            return (
                              <label
                                key={action}
                                className={cn(
                                  'selector-item-row group flex w-full min-w-0 items-center gap-2.5 rounded-xl border border-soft p-2 px-3 shadow-2xs transition-colors select-none has-[:focus-visible]:ring-1 has-[:focus-visible]:ring-zinc-400',
                                  readonly
                                    ? 'cursor-default bg-white shadow-none'
                                    : isChecked
                                      ? 'cursor-pointer'
                                      : 'cursor-pointer bg-white hover:border-zinc-300 hover:bg-zinc-50/50',
                                  isChecked && 'selector-item-row--selected shadow-xs',
                                )}
                                style={isChecked ? {
                                  borderColor: 'var(--selector-item-selected-border)',
                                  backgroundColor: 'var(--selector-item-selected-bg)',
                                } : undefined}
                              >
                                <input
                                  type="checkbox"
                                  className="sr-only"
                                  aria-label={`${row.label} · ${ACTION_LABELS[action]}`}
                                  checked={isChecked}
                                  disabled={readonly}
                                  onChange={event => {
                                    if (readonly) return;
                                    onChange(row.menuKey, action, event.target.checked);
                                  }}
                                />
                                <CheckboxIndicator isSelected={isChecked} readOnly={readonly} />
                                <span className={cn(
                                  'min-w-0 flex-1 break-words text-sm leading-snug text-primary-color',
                                  readonly && !isChecked && 'text-secondary-color',
                                )}>
                                  {ACTION_LABELS[action]}
                                </span>
                              </label>
                            );
                          })}
                        </div>
                      </fieldset>
                    </div>
                  );
                })}
              </div>
            </div>
          ))}
        </div>
      ) : (
        <div className="space-y-3">
          {groupedRows.map(({ group, rows }) => (
            <div key={group} className="space-y-1.5">
              <div className="px-1.5 pt-1 text-xs font-semibold text-secondary-color">
                {group}
              </div>
              <div className="space-y-1.5">
                {rows.map(row => {
                  const assigned = actions.filter(action => row[action] === true).length;
                  const isRowExpanded = hasSearch || Boolean(expandedRows[row.menuKey]);
                  return (
                    <div key={row.menuKey} className="min-w-0 overflow-hidden rounded-xl border border-soft bg-white shadow-2xs">
                      <div className="flex items-center justify-between gap-3 px-3 py-2 transition-colors hover:bg-zinc-50/50">
                        <button
                          type="button"
                          className="flex min-w-0 flex-1 items-center gap-2 text-left"
                          aria-expanded={isRowExpanded}
                          aria-label={`${isRowExpanded ? 'Ocultar' : 'Ver'} permisos de ${row.label}`}
                          onClick={() => setExpandedRows(prev => ({ ...prev, [row.menuKey]: !isRowExpanded }))}
                        >
                          <ChevronRight
                            className={cn(
                              'size-4 shrink-0 text-secondary-color transition-transform',
                              isRowExpanded && 'rotate-90',
                            )}
                            aria-hidden="true"
                          />
                          <FormLayout.Title as="span" className="m-0 truncate leading-none">
                            {row.label}
                          </FormLayout.Title>
                          <span className="shrink-0 text-xs font-medium tabular-nums text-placeholder-color">
                            {assigned} de {actions.length}
                          </span>
                        </button>

                        <div className="w-[220px] shrink-0">
                          <SysRolePermissionSelector
                            label={row.label}
                            permission={row}
                            readonly={readonly}
                            onChange={(action: SysRoleAction, value: boolean) => onChange(row.menuKey, action, value)}
                          />
                        </div>
                      </div>

                      {isRowExpanded && (
                        <fieldset
                          className="min-w-0 border-0 border-t border-slate-200/80 bg-slate-50/50 p-2"
                          disabled={readonly}
                        >
                          <legend className="sr-only">{row.label}</legend>
                          <div className="grid gap-1.5 sm:grid-cols-2">
                            {row.visibleActions.map(action => {
                              const isChecked = row[action] === true;
                              return (
                                <label
                                  key={action}
                                  className={cn(
                                    'selector-item-row group flex w-full min-w-0 items-center gap-2.5 rounded-xl border border-soft p-2 px-3 shadow-2xs transition-colors select-none has-[:focus-visible]:ring-1 has-[:focus-visible]:ring-zinc-400',
                                    readonly
                                      ? 'cursor-default bg-white shadow-none'
                                      : isChecked
                                        ? 'cursor-pointer'
                                        : 'cursor-pointer bg-white hover:border-zinc-300 hover:bg-zinc-50/50',
                                    isChecked && 'selector-item-row--selected shadow-xs',
                                  )}
                                  style={isChecked ? {
                                    borderColor: 'var(--selector-item-selected-border)',
                                    backgroundColor: 'var(--selector-item-selected-bg)',
                                  } : undefined}
                                >
                                  <input
                                    type="checkbox"
                                    className="sr-only"
                                    aria-label={`${row.label} · ${ACTION_LABELS[action]}`}
                                    checked={isChecked}
                                    disabled={readonly}
                                    onChange={event => {
                                      if (readonly) return;
                                      onChange(row.menuKey, action, event.target.checked);
                                    }}
                                  />
                                  <CheckboxIndicator isSelected={isChecked} readOnly={readonly} />
                                  <span className={cn(
                                    'min-w-0 flex-1 break-words text-sm leading-snug text-primary-color',
                                    readonly && !isChecked && 'text-secondary-color',
                                  )}>
                                    {ACTION_LABELS[action]}
                                  </span>
                                </label>
                              );
                            })}
                          </div>
                        </fieldset>
                      )}
                    </div>
                  );
                })}
              </div>
            </div>
          ))}
        </div>
      )}
    </div>
  );
}
