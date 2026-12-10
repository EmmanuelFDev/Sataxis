import { useEffect, useId, useMemo, useRef, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { AlertCircle, ChevronDown, ChevronRight } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { Checkbox } from '@/components/ui/checkbox';
import { Loader } from '@/components/ui/Loaders/Loader';
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import { selectItemClassName } from '@/components/ui/select';
import { CustomSelect } from '@/components/ui/selects/CustomSelect';
import { cn } from '@/lib/utils';
import { EmptyState } from '@/shared/ui/EmptyState/EmptyState';
import { FormLayout } from '@/shared/ui/FormLayout';
import { StaticSearchInput } from '@/shared/ui/Inputs/StaticSearchInput';
import { SelectorActionLabel } from '@/shared/ui/ItemListSelector/ListSelector';
import { CheckboxIndicator } from '@/shared/ui/ItemListSelector/SelectionIndicators';
import { normalizeSearchText } from '@/shared/utils/textSearch';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { getResourcePermissionOptions, type ResourcePermissionOption } from '../api/sysRolesRepository';

const VIEW_OPTIONS = [
  { value: 'all', label: 'Todos' },
  { value: 'selected', label: 'Seleccionados' },
  { value: 'available', label: 'Sin seleccionar' },
];

const DISPLAY_MODE_OPTIONS = [
  { value: 'compact', label: 'Compacta' },
  { value: 'expanded', label: 'Expandida' },
];

type DisplayMode = 'compact' | 'expanded';

function summarizeResourceSelection(
  options: ResourcePermissionOption[],
  selected: Set<string>,
) {
  const assigned = options.filter(option => selected.has(option.key));
  if (assigned.length === 0) return 'Sin permisos';
  if (assigned.length === options.length) return 'Gestión completa';
  if (assigned.length === 1 && assigned[0].key.endsWith('.Read')) return 'Solo lectura';
  return `${assigned.length} de ${options.length} permisos`;
}

function ResourcePermissionPopover({
  resource,
  options,
  selected,
  readOnly,
  protectRecovery,
  onToggleOne,
  onToggleAll,
}: {
  resource: string;
  options: ResourcePermissionOption[];
  selected: Set<string>;
  readOnly: boolean;
  protectRecovery: boolean;
  onToggleOne: (key: string, checked: boolean) => void;
  onToggleAll: (shouldSelect: boolean) => void;
}) {
  const [open, setOpen] = useState(false);
  const triggerRef = useRef<HTMLButtonElement>(null);
  const contentRef = useRef<HTMLDivElement>(null);
  const summary = summarizeResourceSelection(options, selected);
  const assignedCount = options.filter(option => selected.has(option.key)).length;
  const allSelected = options.length > 0 && assignedCount === options.length;
  const someSelected = assignedCount > 0 && !allSelected;

  useEffect(() => {
    if (!open) return;
    const closeOnScroll = (event: Event) => {
      const target = event.target as HTMLElement | null;
      if (target?.closest('[data-resource-permission-popover="true"]')) return;
      setOpen(false);
    };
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
          disabled={readOnly}
          className="flex h-9 w-full min-w-0 items-center justify-between gap-1.5 !rounded-md !border !border-solid border-input-border-soft !bg-white py-2 pr-2 pl-2.5 text-sm font-normal text-primary-color whitespace-nowrap outline-none transition-[color,box-shadow] focus-visible:border-input-border-soft focus-visible:ring-2 focus-visible:ring-[var(--input-focus-border)] data-[state=open]:border-[var(--input-focus-border)] disabled:cursor-default disabled:opacity-50"
          aria-label={`Permisos de ${resource}: ${summary}`}
          onClick={event => event.stopPropagation()}
        >
          <span className="truncate">{summary}</span>
          <ChevronDown className="pointer-events-none size-4 shrink-0 text-muted-foreground opacity-50" aria-hidden="true" />
        </button>
      </PopoverTrigger>
      <PopoverContent
        ref={contentRef}
        data-resource-permission-popover="true"
        role="dialog"
        aria-label={`Permisos de ${resource}`}
        align="end"
        sideOffset={6}
        className="w-[310px] max-h-[300px] overflow-y-auto overscroll-contain rounded-xl border-soft bg-popover p-1.5 shadow-sm sataxis-custom-scrollbar"
        onClick={event => event.stopPropagation()}
      >
        {options.length > 1 && (
          <>
            <label className={cn(selectItemClassName, 'min-h-9 cursor-pointer text-sm font-medium hover:bg-muted hover:text-foreground')}>
              <span>Seleccionar todo</span>
              <Checkbox
                checked={allSelected}
                indeterminate={someSelected}
                disabled={readOnly}
                onCheckedChange={() => onToggleAll(!allSelected)}
              />
            </label>
            <div className="mx-1 my-1 border-t border-soft" />
          </>
        )}
        {options.map(permission => {
          const isChecked = selected.has(permission.key);
          const protectedSelection = protectRecovery && permission.requiredForRecovery && isChecked;
          return (
            <label
              key={permission.key}
              className={cn(
                selectItemClassName,
                'min-h-9 gap-2 text-sm font-normal',
                readOnly || protectedSelection ? 'cursor-not-allowed opacity-70' : 'cursor-pointer hover:bg-muted hover:text-foreground',
              )}
            >
              <span className="min-w-0 flex-1 break-words leading-snug">{permission.action}</span>
              <Checkbox
                checked={isChecked}
                disabled={readOnly || protectedSelection}
                onCheckedChange={checked => {
                  if (readOnly || protectedSelection) return;
                  onToggleOne(permission.key, Boolean(checked));
                }}
              />
            </label>
          );
        })}
      </PopoverContent>
    </Popover>
  );
}

export function SysRoleResourcePermissions({ selectedKeys, readOnly, protectRecovery = false, onChange }: {
  selectedKeys: string[];
  readOnly: boolean;
  protectRecovery?: boolean;
  onChange: (keys: string[]) => void;
}) {
  const id = useId();
  const [search, setSearch] = useState('');
  const [view, setView] = useState('all');
  const [displayMode, setDisplayMode] = useState<DisplayMode>('compact');
  const [expandedRows, setExpandedRows] = useState<Record<string, boolean>>({});
  const { data, isPending, isError, refetch } = useQuery({
    queryKey: [...DOMAIN_QUERIES.sysRoles.keys.domain, 'resource-permissions'],
    queryFn: ({ signal }) => getResourcePermissionOptions(signal),
  });
  const selected = useMemo(() => new Set(selectedKeys), [selectedKeys]);
  const resources = useMemo(() => {
    const groups = new Map<string, ResourcePermissionOption[]>();
    for (const permission of data ?? []) {
      const resourceKey = permission.groupKey ?? permission.key.split('.')[0];
      const group = groups.get(resourceKey) ?? [];
      group.push(permission);
      groups.set(resourceKey, group);
    }
    return [...groups.entries()].map(([key, options]) => ({
      key,
      resource: (options.find(permission => permission.key === `${key}.Read`) ?? options[0]).resource,
      options: [...options].sort((first, second) =>
        Number(second.key.endsWith('.Read')) - Number(first.key.endsWith('.Read'))
        || first.action.localeCompare(second.action, 'es')),
    })).sort((first, second) => first.resource.localeCompare(second.resource, 'es'));
  }, [data]);

  const words = normalizeSearchText(search).split(/\s+/).filter(Boolean);
  const hasSearch = words.length > 0;
  const isExpandedMode = displayMode === 'expanded';

  const visibleResources = resources.map(({ key, resource, options }) => ({
    key,
    resource,
    assigned: options.filter(permission => selected.has(permission.key)).length,
    total: options.length,
    allOptions: options,
    options: options.filter(permission => {
      const hasPermission = selected.has(permission.key);
      if ((view === 'selected' && !hasPermission) || (view === 'available' && hasPermission)) return false;
      const text = normalizeSearchText(`${resource} ${permission.action}`);
      return words.every(word => text.includes(word));
    }),
  })).filter(group => group.options.length > 0);

  const toggleOne = (key: string, shouldSelect: boolean) => {
    if (readOnly) return;
    if (shouldSelect) {
      if (!selected.has(key)) onChange([...selectedKeys, key]);
    } else {
      onChange(selectedKeys.filter(existingKey => existingKey !== key));
    }
  };

  const toggleGroupAll = (options: ResourcePermissionOption[], shouldSelect: boolean) => {
    if (readOnly) return;
    const next = new Set(selectedKeys);
    for (const permission of options) {
      const protectedSelection = protectRecovery && permission.requiredForRecovery && selected.has(permission.key);
      if (shouldSelect) {
        next.add(permission.key);
      } else if (!protectedSelection) {
        next.delete(permission.key);
      }
    }
    onChange([...next]);
  };

  return (
    <section className="flex min-h-0 flex-1 flex-col gap-3 select-none" aria-label="Permisos por recurso">
      <FormLayout.Header
        title="Permisos por recurso"
        subtitle="Define que acciones puede realizar el rol sobre un recurso."
        className="shrink-0"
      />

      <div className="flex shrink-0 flex-wrap items-end gap-3">
        <FormLayout.Item label="Buscar" htmlFor={`${id}-search`} className="min-w-52 flex-1">
          <StaticSearchInput
            id={`${id}-search`}
            placeholder="Buscar recurso o acción…"
            value={search}
            onSearchChange={setSearch}
            debounceMs={0}
            maxLength={200}
          />
        </FormLayout.Item>
        <div className="flex min-w-44 flex-col gap-1">
          <span className="text-xs font-medium text-primary-color">Mostrar</span>
          <CustomSelect
            id={`${id}-view`}
            name="sys-role-resource-view"
            ariaLabel="Mostrar"
            size="full"
            value={view}
            options={VIEW_OPTIONS}
            onChange={event => setView(event.target.value)}
          />
        </div>
        <div className="flex min-w-40 flex-col gap-1">
          <span className="text-xs font-medium text-primary-color">Vista</span>
          <CustomSelect
            id={`${id}-display-mode`}
            name="sys-role-resource-display-mode"
            ariaLabel="Vista"
            size="full"
            value={displayMode}
            options={DISPLAY_MODE_OPTIONS}
            onChange={event => setDisplayMode(event.target.value as DisplayMode)}
          />
        </div>
      </div>

      <div
        className={cn(
          'min-h-0 flex-1 overflow-y-auto overscroll-contain sataxis-custom-scrollbar [scrollbar-gutter:stable]',
          isExpandedMode
            ? 'pr-1.5'
            : 'rounded-2xl border border-slate-200/80 bg-slate-50/50 p-2 shadow-inner',
        )}
        role="region"
        aria-label="Lista de permisos por recurso"
        tabIndex={0}
      >
        {isPending && (
          <div role="status" className="flex h-full min-h-full flex-col items-center justify-center gap-2 py-8 text-xs text-placeholder-color">
            <Loader type="spinner" size={20} withWrapper={false} />
            <span>Cargando permisos…</span>
          </div>
        )}
        {isError && (
          <div role="status" className="flex h-full min-h-full items-center justify-center">
            <EmptyState
              icon={<AlertCircle />}
              title="No se pudieron consultar los permisos"
              description="Ocurrió un problema al cargar la lista de permisos por recurso."
              size="sm"
              action={<Button type="button" variant="ghost" size="sm" onClick={() => void refetch()}>Reintentar</Button>}
            />
          </div>
        )}
        {!isPending && !isError && visibleResources.length === 0 && (
          <div role="status" className="flex h-full min-h-full items-center justify-center">
            <EmptyState
              title="Sin coincidencias"
              description="No hay permisos que coincidan con los filtros."
              size="sm"
            />
          </div>
        )}

        {!isPending && !isError && visibleResources.length > 0 && (
          <div className={isExpandedMode ? 'space-y-4 pb-2' : 'space-y-2'}>
            {visibleResources.map(({ key, resource, assigned, total, allOptions, options }) => {
              const isRowExpanded = isExpandedMode || hasSearch || Boolean(expandedRows[key]);
              const allSelected = assigned === total;

              if (isExpandedMode) {
                return (
                  <div key={key} className="flex min-w-0 flex-col gap-1.5">
                    <div className="flex min-h-[26px] items-center justify-between gap-2 px-0.5">
                      <div className="flex min-w-0 items-baseline gap-1.5">
                        <FormLayout.Title as="span" className="m-0 truncate leading-none">
                          {resource}
                        </FormLayout.Title>
                        <span className="shrink-0 text-xs font-medium tabular-nums text-placeholder-color">
                          {assigned} de {total}
                        </span>
                      </div>
                      {!readOnly && (
                        <button
                          type="button"
                          className="cursor-pointer font-normal text-placeholder-color transition-colors hover:text-slate-700"
                          onClick={() => toggleGroupAll(allOptions, !allSelected)}
                        >
                          <SelectorActionLabel>{allSelected ? 'Quitar todo' : 'Seleccionar todo'}</SelectorActionLabel>
                        </button>
                      )}
                    </div>

                    <fieldset
                      className="min-w-0 rounded-2xl border border-slate-200/80 bg-slate-50/50 p-2 shadow-inner"
                      disabled={readOnly}
                    >
                      <legend className="sr-only">{resource}</legend>
                      <div className="grid gap-1.5 sm:grid-cols-2">
                        {options.map(permission => {
                          const isChecked = selected.has(permission.key);
                          const protectedSelection = protectRecovery && permission.requiredForRecovery && isChecked;
                          const isInactive = readOnly || protectedSelection;

                          return (
                            <label
                              key={permission.key}
                              className={cn(
                                'selector-item-row group flex w-full min-w-0 items-center gap-2.5 rounded-xl border border-soft p-2 px-3 shadow-2xs transition-colors select-none has-[:focus-visible]:ring-1 has-[:focus-visible]:ring-zinc-400',
                                protectedSelection
                                  ? 'cursor-not-allowed border-slate-200/80 bg-gray-50/70 shadow-none'
                                  : readOnly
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
                                aria-label={`${resource} · ${permission.action}`}
                                checked={isChecked}
                                disabled={protectedSelection}
                                onChange={event => {
                                  if (readOnly || protectedSelection) return;
                                  toggleOne(permission.key, event.target.checked);
                                }}
                              />
                              <CheckboxIndicator
                                isSelected={isChecked}
                                disabled={protectedSelection}
                                readOnly={readOnly}
                              />
                              <span className={cn(
                                'min-w-0 flex-1 break-words text-sm leading-snug text-primary-color',
                                isInactive && !isChecked && 'text-secondary-color',
                              )}>
                                {permission.action}
                              </span>
                            </label>
                          );
                        })}
                      </div>
                    </fieldset>
                  </div>
                );
              }

              return (
                <div key={key} className="min-w-0 overflow-hidden rounded-xl border border-soft bg-white shadow-2xs">
                  <div className="flex items-center justify-between gap-3 px-3 py-2 transition-colors hover:bg-zinc-50/50">
                    <button
                      type="button"
                      className="flex min-w-0 flex-1 items-center gap-2 text-left"
                      aria-expanded={isRowExpanded}
                      aria-label={`${isRowExpanded ? 'Ocultar' : 'Ver'} permisos de ${resource}`}
                      onClick={() => setExpandedRows(prev => ({ ...prev, [key]: !isRowExpanded }))}
                    >
                      <ChevronRight
                        className={cn(
                          'size-4 shrink-0 text-secondary-color transition-transform',
                          isRowExpanded && 'rotate-90',
                        )}
                        aria-hidden="true"
                      />
                      <FormLayout.Title as="span" className="m-0 truncate leading-none">
                        {resource}
                      </FormLayout.Title>
                      <span className="shrink-0 text-xs font-medium tabular-nums text-placeholder-color">
                        {assigned} de {total}
                      </span>
                    </button>

                    <div className="w-[220px] shrink-0">
                      <ResourcePermissionPopover
                        resource={resource}
                        options={allOptions}
                        selected={selected}
                        readOnly={readOnly}
                        protectRecovery={protectRecovery}
                        onToggleOne={toggleOne}
                        onToggleAll={shouldSelect => toggleGroupAll(allOptions, shouldSelect)}
                      />
                    </div>
                  </div>

                  {isRowExpanded && (
                    <fieldset
                      className="min-w-0 border-0 border-t border-slate-200/80 bg-slate-50/50 p-2"
                      disabled={readOnly}
                    >
                      <legend className="sr-only">{resource}</legend>
                      <div className="grid gap-1.5 sm:grid-cols-2">
                        {options.map(permission => {
                          const isChecked = selected.has(permission.key);
                          const protectedSelection = protectRecovery && permission.requiredForRecovery && isChecked;
                          const isInactive = readOnly || protectedSelection;

                          return (
                            <label
                              key={permission.key}
                              className={cn(
                                'selector-item-row group flex w-full min-w-0 items-center gap-2.5 rounded-xl border border-soft p-2 px-3 shadow-2xs transition-colors select-none has-[:focus-visible]:ring-1 has-[:focus-visible]:ring-zinc-400',
                                protectedSelection
                                  ? 'cursor-not-allowed border-slate-200/80 bg-gray-50/70 shadow-none'
                                  : readOnly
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
                                aria-label={`${resource} · ${permission.action}`}
                                checked={isChecked}
                                disabled={protectedSelection}
                                onChange={event => {
                                  if (readOnly || protectedSelection) return;
                                  toggleOne(permission.key, event.target.checked);
                                }}
                              />
                              <CheckboxIndicator
                                isSelected={isChecked}
                                disabled={protectedSelection}
                                readOnly={readOnly}
                              />
                              <span className={cn(
                                'min-w-0 flex-1 break-words text-sm leading-snug text-primary-color',
                                isInactive && !isChecked && 'text-secondary-color',
                              )}>
                                {permission.action}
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
        )}
      </div>
    </section>
  );
}
