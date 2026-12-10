import Button from '@/components/ui/AxisButton/Button';
import { DatePicker } from '@/components/ui/DatePicker';
import { Popover, PopoverAnchor, PopoverContent } from '@/components/ui/popover';
import { selectItemClassName } from '@/components/ui/select';
import {
  DropdownMenu,
  DropdownMenuContent,
  DropdownMenuItem,
  DropdownMenuSeparator,
  DropdownMenuSub,
  DropdownMenuSubContent,
  DropdownMenuSubTrigger,
  DropdownMenuTrigger,
} from '@/components/ui/dropdown-menu';
import { AdvancedFiltersButton } from '@/shared/ui/Buttons/AdvancedFiltersButton';
import { filterPillClassName, filterPillRemoveButtonClassName } from '@/shared/ui/FilterBar/filterPillStyles';
import { SingleSelectCombobox } from '@/shared/ui/SingleSelectCombobox';
import { ComboboxSearchField } from '@/shared/ui/MultiSelectCombobox/ComboboxSearchField';
import { cn } from '@/lib/utils';
import { normalizeSearchText } from '@/shared/utils/textSearch';
import { CalendarDays, CalendarRange, Check, Loader2, Search, SlidersHorizontal, X } from 'lucide-react';
import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import {
  clearTableFilter,
  getTableFilterDisplayValue,
  isTableFilterActive,
  type DateRangeTableFilterDefinition,
  type MultiSelectTableFilterDefinition,
  type SingleSelectTableFilterDefinition,
  type TableFilterDateRangeValue,
  type TableFilterDefinition,
  type TextTableFilterDefinition,
} from './tableFilterTypes';

export interface TableFiltersProps {
  filters: readonly TableFilterDefinition[];
  label?: string;
  className?: string;
  showActiveFilterPills?: boolean;
}

function parseLocalDate(value: string): Date | undefined {
  if (!value) return undefined;
  const [year, month, day] = value.split('-').map(Number);
  if (!year || !month || !day) return undefined;
  return new Date(year, month - 1, day);
}

function formatLocalDate(value?: Date): string {
  if (!value) return '';
  const year = value.getFullYear();
  const month = String(value.getMonth() + 1).padStart(2, '0');
  const day = String(value.getDate()).padStart(2, '0');
  return `${year}-${month}-${day}`;
}

function FilterIcon({ children }: { children?: ReactNode }) {
  return (
    <span className="flex size-4 shrink-0 items-center justify-center text-secondary-color [&>svg]:size-4">
      {children}
    </span>
  );
}

type SelectTableFilterDefinition = SingleSelectTableFilterDefinition | MultiSelectTableFilterDefinition;

function DateRangeEditor({ value, onChange, onClear, onCancel, onApply }: {
  value: TableFilterDateRangeValue;
  onChange: (value: TableFilterDateRangeValue) => void;
  onClear: () => void;
  onCancel: () => void;
  onApply: () => void;
}) {
  return <div className="flex w-full flex-col gap-2">
    <DatePicker
      inline
      mode="range"
      size="sm"
      showSelectedSummary={false}
      className="w-full max-w-full border-0 p-0 shadow-none"
      value={{
        from: parseLocalDate(value.from),
        to: parseLocalDate(value.to),
      }}
      onChange={range => onChange({
        from: formatLocalDate(range?.from),
        to: formatLocalDate(range?.to),
      })}
      numberOfMonths={1}
    />
    <div className="flex items-center justify-between gap-1.5 pt-1">
      <Button variant="ghost" size="sm" type="button" onClick={onClear}>
        Limpiar
      </Button>
      <div className="flex items-center gap-1.5">
        <Button variant="ghost" size="sm" type="button" onClick={onCancel}>
          Cancelar
        </Button>
        <Button variant="primary" size="sm" type="button" onClick={onApply}>
          Aplicar
        </Button>
      </div>
    </div>
  </div>;
}

function DateRangeMenuEditor({ filter, onClose }: {
  filter: DateRangeTableFilterDefinition;
  onClose: () => void;
}) {
  const [value, setValue] = useState<TableFilterDateRangeValue>(filter.value);
  return <DateRangeEditor
    value={value}
    onChange={setValue}
    onClear={() => setValue({ from: '', to: '' })}
    onCancel={onClose}
    onApply={() => {
      filter.onValueChange(value);
      onClose();
    }}
  />;
}

function SelectOptionsSearch({
  value,
  placeholder,
  onChange,
}: {
  value: string;
  placeholder?: string;
  onChange: (value: string) => void;
}) {
  return (
    <ComboboxSearchField
      autoFocus
      value={value}
      placeholder={placeholder ?? 'Buscar...'}
      onChange={onChange}
      onKeyDown={event => event.stopPropagation()}
      surface="transparent"
    />
  );
}

function useVisibleFilterOptions(filter: SelectTableFilterDefinition) {
  const [localSearch, setLocalSearch] = useState('');
  const search = filter.searchValue ?? localSearch;
  const setSearch = (value: string) => {
    setLocalSearch(value);
    filter.onSearchChange?.(value);
  };
  const normalizedSearch = normalizeSearchText(search);
  const options = filter.onSearchChange || !normalizedSearch
    ? filter.options
    : filter.options.filter(option => normalizeSearchText(option.label).includes(normalizedSearch));
  return { search, setSearch, options };
}

function requestNextFilterPage(
  event: React.UIEvent<HTMLDivElement>,
  filter: SelectTableFilterDefinition,
) {
  if (!filter.hasNextPage || filter.isFetchingNextPage || !filter.fetchNextPage) return;
  const element = event.currentTarget;
  const remaining = element.scrollHeight - element.scrollTop - element.clientHeight;
  if (remaining <= 32) void filter.fetchNextPage();
}

function SelectFilterOptions({ filter }: { filter: SingleSelectTableFilterDefinition }) {
  const searchable = useVisibleFilterOptions(filter);
  const selectableOptions = filter.showEmptyOption
    ? filter.options
    : filter.options.filter(option => option.value !== filter.emptyValue);
  const visibleOptions = filter.showEmptyOption
    ? searchable.options
    : searchable.options.filter(option => option.value !== filter.emptyValue);
  const hasOptionIcons = selectableOptions.some(option => Boolean(option.icon));

  return (
    <>
      {filter.buscador && (
        <SelectOptionsSearch
          value={searchable.search}
          placeholder={filter.searchPlaceholder}
          onChange={searchable.setSearch}
        />
      )}
      <div
        className="max-h-[230px] space-y-0.5 overflow-y-auto overscroll-contain"
        onScroll={event => requestNextFilterPage(event, filter)}
      >
        {visibleOptions.map(option => (
          <DropdownMenuItem
            key={option.value}
            role="menuitemradio"
            aria-checked={filter.value === option.value}
            className={cn(
              selectItemClassName,
              'min-w-44',
              filter.value === option.value && 'bg-muted font-semibold text-foreground',
            )}
            onSelect={() => filter.onValueChange(option.value)}
          >
            {hasOptionIcons && <FilterIcon>{option.icon}</FilterIcon>}
            <span className="min-w-0 flex-1">
              <span className="block truncate">{option.label}</span>
              {option.description && (
                <span className="mt-0.5 block text-xs font-normal leading-4 text-secondary-color">
                  {option.description}
                </span>
              )}
            </span>
            <span className="pointer-events-none flex size-4 shrink-0 items-center justify-center">
              <Check
                aria-hidden="true"
                className={cn(
                  'size-3.5 text-foreground stroke-[2.5]',
                  filter.value === option.value ? 'opacity-100' : 'opacity-0',
                )}
              />
            </span>
          </DropdownMenuItem>
        ))}
        {filter.isLoading && visibleOptions.length === 0 && (
          <div className="flex min-h-14 items-center justify-center" role="status" aria-label="Cargando opciones">
            <Loader2 className="size-4 animate-spin text-secondary-color" aria-hidden="true" />
          </div>
        )}
        {!filter.isLoading && visibleOptions.length === 0 && (
          <p className="px-2 py-3 text-center text-xs text-secondary-color">Sin opciones</p>
        )}
        {filter.isFetchingNextPage && (
          <p className="px-2 py-2 text-center text-xs text-secondary-color">Cargando más...</p>
        )}
      </div>
    </>
  );
}

function MultiSelectFilterOptions({ filter }: { filter: MultiSelectTableFilterDefinition }) {
  const searchable = useVisibleFilterOptions(filter);
  const hasOptionIcons = filter.options.some(option => Boolean(option.icon));

  const toggleOption = (value: string) => {
    const nextValues = filter.values.includes(value)
      ? filter.values.filter(currentValue => currentValue !== value)
      : [...filter.values, value];
    filter.onValuesChange(nextValues);
  };

  return (
    <>
      {filter.buscador && <SelectOptionsSearch value={searchable.search} placeholder={filter.searchPlaceholder} onChange={searchable.setSearch} />}
      <div
        className="max-h-[230px] space-y-0.5 overflow-y-auto overscroll-contain"
        onScroll={event => requestNextFilterPage(event, filter)}
      >
        {searchable.options.map((option, optionIndex) => {
          const selected = filter.values.includes(option.value);
          const showsGroup = Boolean(option.group)
            && searchable.options[optionIndex - 1]?.group !== option.group;
          return (
            <div key={option.value} role="presentation">
              {showsGroup && (
                <div className="sticky top-0 z-10 flex min-h-7 items-center bg-popover px-2.5 text-[11px] font-semibold text-primary-color">
                  {option.group}
                </div>
              )}
              <DropdownMenuItem
                role="menuitemcheckbox"
                aria-checked={selected}
                className={cn(
                  selectItemClassName,
                  'min-w-44',
                  selected && 'bg-muted font-semibold text-foreground',
                )}
                onSelect={event => {
                  event.preventDefault();
                  toggleOption(option.value);
                }}
              >
                {hasOptionIcons && <FilterIcon>{option.icon}</FilterIcon>}
                <span className="min-w-0 flex-1 truncate">{option.label}</span>
                <span className="pointer-events-none flex size-4 shrink-0 items-center justify-center">
                  <Check
                    aria-hidden="true"
                    className={`size-3.5 text-foreground stroke-[2.5] ${selected ? 'opacity-100' : 'opacity-0'}`}
                  />
                </span>
              </DropdownMenuItem>
            </div>
          );
        })}
        {filter.isLoading && searchable.options.length === 0 && (
          <div className="flex min-h-14 items-center justify-center" role="status" aria-label="Cargando opciones">
            <Loader2 className="size-4 animate-spin text-secondary-color" aria-hidden="true" />
          </div>
        )}
        {!filter.isLoading && searchable.options.length === 0 && (
          <p className="px-2 py-3 text-center text-xs text-secondary-color">Sin opciones</p>
        )}
        {filter.isFetchingNextPage && (
          <p className="px-2 py-2 text-center text-xs text-secondary-color">Cargando más...</p>
        )}
      </div>
    </>
  );
}

interface EditableFilterPillProps {
  filter: TableFilterDefinition;
  onEditDateRange: (filter: DateRangeTableFilterDefinition, anchorElement?: HTMLElement | null) => void;
  onEditText: (filter: TextTableFilterDefinition, anchorElement?: HTMLElement | null) => void;
}

function EditableFilterPill({ filter, onEditDateRange, onEditText }: EditableFilterPillProps) {
  const displayValue = getTableFilterDisplayValue(filter);
  const editLabel = `Editar filtro ${filter.label}: ${displayValue}`;
  if (filter.kind === 'single-select') {
    return (
      <SingleSelectCombobox
        title={editLabel}
        value={filter.value}
        options={filter.options
          .filter(option => option.value !== filter.emptyValue)
          .map(option => ({
            value: option.value,
            label: option.label,
            icon: option.icon,
          }))}
        onValueChange={value => filter.onValueChange(value || filter.emptyValue)}
        placeholder={filter.label}
        searchPlaceholder={filter.searchPlaceholder ?? `Buscar ${filter.label.toLocaleLowerCase('es-AR')}...`}
        searchable={filter.buscador ?? false}
        clearable
        disabled={filter.disabled}
        isLoading={filter.isLoading}
        triggerVariant="tableFilter"
        triggerIcon={filter.icon}
        triggerLabel={filter.label}
        search={filter.searchValue}
        onSearchChange={filter.onSearchChange}
        remoteSearch={Boolean(filter.onSearchChange)}
        pagingMode={filter.fetchNextPage ? 'infinite' : undefined}
        hasNextPage={filter.hasNextPage}
        isFetchingNextPage={filter.isFetchingNextPage}
        fetchNextPage={filter.fetchNextPage}
        onOpenChange={filter.onOpenChange}
      />
    );
  }
  const selectedOption = filter.kind === 'multi-select' && filter.values.length === 1
    ? filter.options.find(option => option.value === filter.values[0])
    : undefined;
  const pillBody = (
    <button
      type="button"
      className="flex min-w-0 cursor-pointer items-center gap-1.5 text-xs text-primary-color outline-none"
      aria-label={editLabel}
      onClick={filter.kind === 'date-range'
        ? event => onEditDateRange(filter, event.currentTarget.closest('span') ?? event.currentTarget)
        : filter.kind === 'text' ? event => onEditText(filter, event.currentTarget.closest('span') ?? event.currentTarget) : undefined}
    >
      <FilterIcon>
        {selectedOption?.icon ?? filter.icon ?? (filter.kind === 'date-range' ? <CalendarDays /> : <SlidersHorizontal />)}
      </FilterIcon>
      <span className="shrink-0 font-medium">{filter.label}</span>
      <span className="max-w-64 truncate text-secondary-color">{displayValue}</span>
    </button>
  );

  return (
    <span
      className={filterPillClassName}
      title={`${filter.label}: ${displayValue}`}
    >
      {filter.kind === 'multi-select' ? (
        <DropdownMenu>
          <DropdownMenuTrigger asChild>{pillBody}</DropdownMenuTrigger>
          <DropdownMenuContent align="start" className="min-w-48 space-y-0.5 rounded-xl p-1.5 shadow-sm">
            <MultiSelectFilterOptions filter={filter} />
          </DropdownMenuContent>
        </DropdownMenu>
      ) : pillBody}
      <button
        type="button"
        onClick={() => clearTableFilter(filter)}
        className={filterPillRemoveButtonClassName}
        aria-label={`Quitar filtro ${filter.label}`}
        title={`Quitar filtro ${filter.label}`}
      >
        <X className="size-3.5" aria-hidden="true" />
      </button>
    </span>
  );
}

export function TableFilters({
  filters,
  label = 'Filtros avanzados',
  className = '',
  showActiveFilterPills = true,
}: TableFiltersProps) {
  const [menuOpen, setMenuOpen] = useState(false);
  const [editingDateFilterId, setEditingDateFilterId] = useState<string | null>(null);
  const [temporaryDateRange, setTemporaryDateRange] = useState<TableFilterDateRangeValue>({
    from: '',
    to: '',
  });
  const [editingTextFilterId, setEditingTextFilterId] = useState<string | null>(null);
  const [temporaryTextValue, setTemporaryTextValue] = useState('');
  const [additionalFilterSearch, setAdditionalFilterSearch] = useState('');
  const [openFilterSubmenuId, setOpenFilterSubmenuId] = useState<string | null>(null);
  const menuTriggerRef = useRef<HTMLSpanElement | null>(null);
  const textAnchorRef = useRef<HTMLElement | null>(null);
  const textInputRef = useRef<HTMLInputElement | null>(null);
  const openingTextEditorRef = useRef(false);

  const closeOpenFilterSubmenu = useCallback(() => {
    if (!openFilterSubmenuId) return;
    const openFilter = filters.find(filter => filter.id === openFilterSubmenuId);
    if (openFilter?.kind === 'single-select' || openFilter?.kind === 'multi-select') {
      openFilter.onOpenChange?.(false);
    }
    setOpenFilterSubmenuId(null);
  }, [filters, openFilterSubmenuId]);

  useEffect(() => {
    if (!openFilterSubmenuId) return;
    const closeWhenAnchorMoves = (event: Event) => {
      const target = event.target;
      if (target instanceof Element && target.closest('[data-table-filter-submenu-content]')) return;
      closeOpenFilterSubmenu();
    };
    document.addEventListener('scroll', closeWhenAnchorMoves, true);
    return () => document.removeEventListener('scroll', closeWhenAnchorMoves, true);
  }, [closeOpenFilterSubmenu, openFilterSubmenuId]);

  const activeFilters = useMemo(() => filters.filter(isTableFilterActive), [filters]);
  const configurationFilters = useMemo(() => filters.filter(filter => filter.group === 'configuration'), [filters]);
  const primaryFilters = useMemo(() => filters.filter(filter => !filter.group), [filters]);
  const additionalFilters = useMemo(() => filters.filter(filter => filter.group === 'additional'), [filters]);
  const visibleAdditionalFilters = useMemo(() => {
    const normalizedSearch = normalizeSearchText(additionalFilterSearch);
    if (!normalizedSearch) return additionalFilters;
    return additionalFilters.filter(filter => normalizeSearchText(filter.label).includes(normalizedSearch));
  }, [additionalFilterSearch, additionalFilters]);
  const activeAdditionalCount = useMemo(
    () => additionalFilters.filter(isTableFilterActive).length,
    [additionalFilters],
  );
  const additionalFilterSections = useMemo(() => {
    const sections = new Map<string, TableFilterDefinition[]>();
    visibleAdditionalFilters.forEach(filter => {
      const section = filter.section?.trim() || 'Otros filtros';
      const sectionFilters = sections.get(section) ?? [];
      sectionFilters.push(filter);
      sections.set(section, sectionFilters);
    });
    return [...sections.entries()];
  }, [visibleAdditionalFilters]);
  const editingDateFilter = filters.find(
    (filter): filter is DateRangeTableFilterDefinition =>
      filter.kind === 'date-range' && filter.id === editingDateFilterId,
  );
  const editingTextFilter = filters.find(
    (filter): filter is TextTableFilterDefinition => filter.kind === 'text' && filter.id === editingTextFilterId,
  );

  const dateAnchorRef = useRef<HTMLElement | null>(null);
  const openingDateEditorRef = useRef(false);

  const openDateEditor = (filter: DateRangeTableFilterDefinition, anchorElement?: HTMLElement | null) => {
    openingDateEditorRef.current = true;
    dateAnchorRef.current = anchorElement ?? menuTriggerRef.current;
    setTemporaryDateRange(filter.value);
    setEditingDateFilterId(filter.id);
    setMenuOpen(false);
  };

  const closeDateEditor = () => {
    openingDateEditorRef.current = false;
    setEditingDateFilterId(null);
    setTemporaryDateRange({ from: '', to: '' });
  };

  const applyDateRange = () => {
    if (!editingDateFilter) return;
    editingDateFilter.onValueChange(temporaryDateRange);
    closeDateEditor();
  };

  const clearDateRange = () => {
    setTemporaryDateRange({ from: '', to: '' });
  };

  const openTextEditor = (filter: TextTableFilterDefinition, anchorElement?: HTMLElement | null) => {
    openingTextEditorRef.current = true;
    textAnchorRef.current = anchorElement ?? menuTriggerRef.current;
    setTemporaryTextValue(filter.value);
    setEditingTextFilterId(filter.id);
    setMenuOpen(false);
  };
  const closeTextEditor = () => {
    openingTextEditorRef.current = false;
    setEditingTextFilterId(null);
    setTemporaryTextValue('');
  };
  const applyTextFilter = () => {
    if (!editingTextFilter) return;
    editingTextFilter.onValueChange(temporaryTextValue.trim());
    closeTextEditor();
  };

  const renderMenuFilterItem = (filter: TableFilterDefinition) => {
    if (filter.kind === 'single-select' || filter.kind === 'multi-select') {
      return (
        <DropdownMenuSub
          key={filter.id}
          open={openFilterSubmenuId === filter.id}
          onOpenChange={open => {
            setOpenFilterSubmenuId(current => open ? filter.id : current === filter.id ? null : current);
            filter.onOpenChange?.(open);
          }}
        >
          <DropdownMenuSubTrigger
            disabled={filter.disabled}
            className={selectItemClassName}
          >
            <FilterIcon>{filter.icon ?? <SlidersHorizontal />}</FilterIcon>
            <span className="min-w-0 flex-1 truncate">{filter.label}</span>
            {isTableFilterActive(filter) && (
              <span className="max-w-24 truncate text-xs text-secondary-color">
                {getTableFilterDisplayValue(filter)}
              </span>
            )}
          </DropdownMenuSubTrigger>
          <DropdownMenuSubContent
            sideOffset={4}
            data-table-filter-submenu-content={filter.id}
            className={cn(
              'space-y-0.5 rounded-xl p-1.5 shadow-sm',
              filter.kind === 'single-select' && filter.options.some(option => option.description)
                ? 'min-w-80'
                : 'min-w-60',
            )}
          >
            {filter.kind === 'single-select'
              ? <SelectFilterOptions filter={filter} />
              : <MultiSelectFilterOptions filter={filter} />}
          </DropdownMenuSubContent>
        </DropdownMenuSub>
      );
    }

    if (filter.kind === 'date-range') {
      if (filter.presets?.length) {
        return (
          <DropdownMenuSub
            key={filter.id}
            open={openFilterSubmenuId === filter.id}
            onOpenChange={open => setOpenFilterSubmenuId(current => open ? filter.id : current === filter.id ? null : current)}
          >
            <DropdownMenuSubTrigger disabled={filter.disabled} className={selectItemClassName}>
              <FilterIcon>{filter.icon ?? <CalendarDays />}</FilterIcon>
              <span className="min-w-0 flex-1 truncate">{filter.label}</span>
              {isTableFilterActive(filter) && <span className="max-w-28 truncate text-xs text-secondary-color">
                {getTableFilterDisplayValue(filter)}
              </span>}
            </DropdownMenuSubTrigger>
            <DropdownMenuSubContent
              sideOffset={4}
              data-table-filter-submenu-content={filter.id}
              className="min-w-60 space-y-0.5 rounded-xl p-1.5 shadow-sm"
            >
              {filter.presets.map(preset => <DropdownMenuItem
                key={preset.id}
                className={selectItemClassName}
                onSelect={() => filter.onValueChange(preset.value)}
              >
                <FilterIcon><CalendarDays /></FilterIcon>
                <span className="min-w-0 flex-1 truncate">{preset.label}</span>
                <Check className={cn(
                  'size-3.5 shrink-0 text-primary-color',
                  filter.value.from === preset.value.from && filter.value.to === preset.value.to
                    ? 'opacity-100'
                    : 'opacity-0',
                )} aria-hidden="true" />
              </DropdownMenuItem>)}
              <DropdownMenuSeparator />
              <DropdownMenuSub>
                <DropdownMenuSubTrigger className={selectItemClassName}>
                  <FilterIcon><CalendarRange /></FilterIcon>
                  <span className="min-w-0 flex-1 truncate">{filter.customLabel ?? 'Personalizado'}</span>
                </DropdownMenuSubTrigger>
                <DropdownMenuSubContent
                  sideOffset={4}
                  className="w-[280px] max-w-[280px] overflow-hidden rounded-xl p-3 shadow-lg"
                >
                  <DateRangeMenuEditor filter={filter} onClose={() => setMenuOpen(false)} />
                </DropdownMenuSubContent>
              </DropdownMenuSub>
            </DropdownMenuSubContent>
          </DropdownMenuSub>
        );
      }
      return (
        <DropdownMenuItem
          key={filter.id}
          disabled={filter.disabled}
          className={selectItemClassName}
          onSelect={() => openDateEditor(filter, menuTriggerRef.current)}
        >
          <FilterIcon>{filter.icon ?? <CalendarDays />}</FilterIcon>
          <span className="min-w-0 flex-1 truncate">{filter.label}</span>
          {isTableFilterActive(filter) && (
            <span className="max-w-28 truncate text-xs text-secondary-color">
              {getTableFilterDisplayValue(filter)}
            </span>
          )}
        </DropdownMenuItem>
      );
    }

    return (
      <DropdownMenuItem
        key={filter.id}
        disabled={filter.disabled}
        className={selectItemClassName}
        onSelect={() => openTextEditor(filter, menuTriggerRef.current)}
      >
        <FilterIcon>{filter.icon ?? <Search />}</FilterIcon>
        <span className="min-w-0 flex-1 truncate">{filter.label}</span>
        {isTableFilterActive(filter) && <span className="max-w-28 truncate text-xs text-secondary-color">{filter.value}</span>}
      </DropdownMenuItem>
    );
  };

  return (
    <>
      <div
        className={`flex shrink-0 flex-wrap items-center gap-2 py-1 ${className}`.trim()}
        aria-label="Filtros de tabla"
      >
        <DropdownMenu
          open={menuOpen}
          onOpenChange={open => {
            setMenuOpen(open);
            if (!open) closeOpenFilterSubmenu();
          }}
        >
          <DropdownMenuTrigger asChild>
            <span ref={menuTriggerRef} className="inline-flex shrink-0">
              <AdvancedFiltersButton
                label={label}
                activeCount={activeFilters.length}
                onClick={() => undefined}
              />
            </span>
          </DropdownMenuTrigger>
          <DropdownMenuContent
            align="start"
            className="min-w-60 space-y-0.5 overflow-hidden rounded-xl p-1.5 shadow-sm"
            onCloseAutoFocus={event => {
              if (openingTextEditorRef.current || openingDateEditorRef.current) {
                event.preventDefault();
                openingTextEditorRef.current = false;
                openingDateEditorRef.current = false;
              }
            }}
          >
            {configurationFilters.map(renderMenuFilterItem)}
            {primaryFilters.map(renderMenuFilterItem)}
            {additionalFilters.length > 0 && (
              <DropdownMenuSub
                onOpenChange={open => {
                  if (!open) setAdditionalFilterSearch('');
                }}
              >
                <DropdownMenuSubTrigger className={selectItemClassName}>
                  <FilterIcon><SlidersHorizontal /></FilterIcon>
                  <span className="min-w-0 flex-1 truncate">Filtros adicionales</span>
                  {activeAdditionalCount > 0 && (
                    <span className="max-w-24 truncate text-xs text-secondary-color">
                      {activeAdditionalCount}
                    </span>
                  )}
                </DropdownMenuSubTrigger>
                <DropdownMenuSubContent
                  sideOffset={4}
                  className="min-w-60 overflow-hidden rounded-xl p-1.5 shadow-sm"
                >
                  <div className="mb-1.5">
                    <SelectOptionsSearch
                      value={additionalFilterSearch}
                      placeholder="Buscar filtro..."
                      onChange={setAdditionalFilterSearch}
                    />
                  </div>
                  <div className="max-h-72 space-y-0.5 overflow-y-auto overscroll-contain">
                    {additionalFilterSections.map(([section, sectionFilters]) => (
                      <div key={section} role="group" aria-label={section}>
                        <div className="sticky top-0 z-10 flex min-h-7 items-center bg-popover px-2.5 text-[11px] font-semibold text-primary-color">
                          {section}
                        </div>
                        {sectionFilters.map(renderMenuFilterItem)}
                      </div>
                    ))}
                    {visibleAdditionalFilters.length === 0 && (
                      <p className="px-2 py-3 text-center text-xs text-secondary-color">
                        No se encontraron filtros
                      </p>
                    )}
                  </div>
                </DropdownMenuSubContent>
              </DropdownMenuSub>
            )}
          </DropdownMenuContent>
        </DropdownMenu>

        {showActiveFilterPills && activeFilters.map(filter => (
          <EditableFilterPill
            key={filter.id}
            filter={filter}
            onEditDateRange={openDateEditor}
            onEditText={openTextEditor}
          />
        ))}
      </div>

      <Popover
        open={Boolean(editingDateFilter)}
        onOpenChange={nextOpen => {
          if (!nextOpen) closeDateEditor();
        }}
      >
        <PopoverAnchor virtualRef={dateAnchorRef.current ? dateAnchorRef : menuTriggerRef} />
        <PopoverContent
          align="start"
          sideOffset={6}
          style={{ width: '280px', maxWidth: '280px' }}
          className="w-[280px] max-w-[280px] overflow-hidden rounded-xl border border-soft bg-background p-3 shadow-lg"
        >
          <DateRangeEditor
            value={temporaryDateRange}
            onChange={setTemporaryDateRange}
            onClear={clearDateRange}
            onCancel={closeDateEditor}
            onApply={applyDateRange}
          />
        </PopoverContent>
      </Popover>

      <Popover
        open={Boolean(editingTextFilter)}
        onOpenChange={nextOpen => {
          if (!nextOpen) closeTextEditor();
        }}
      >
        <PopoverAnchor virtualRef={textAnchorRef.current ? textAnchorRef : menuTriggerRef} />
        <PopoverContent
          align="start"
          sideOffset={6}
          className="w-72 rounded-xl border border-soft bg-background p-3 shadow-lg"
          onOpenAutoFocus={event => {
            event.preventDefault();
            requestAnimationFrame(() => {
              textInputRef.current?.focus();
              textInputRef.current?.select();
            });
          }}
        >
          <div className="flex flex-col gap-2.5">
            <input
              ref={textInputRef}
              autoFocus
              aria-label={editingTextFilter?.label ?? 'Filtro'}
              className="h-8 w-full rounded-md border border-input-border-soft bg-background px-2.5 text-xs text-primary-color outline-none focus:border-primary"
              value={temporaryTextValue}
              placeholder={editingTextFilter?.placeholder ?? 'Buscar...'}
              onChange={event => setTemporaryTextValue(event.target.value)}
              onKeyDown={event => {
                if (event.key === 'Enter') {
                  event.preventDefault();
                  applyTextFilter();
                } else if (event.key === 'Escape') {
                  event.preventDefault();
                  closeTextEditor();
                }
              }}
            />
            <div className="flex items-center justify-end gap-1.5">
              <Button variant="ghost" size="sm" type="button" onClick={closeTextEditor}>
                Cancelar
              </Button>
              <Button variant="primary" size="sm" type="button" onClick={applyTextFilter}>
                Aplicar
              </Button>
            </div>
          </div>
        </PopoverContent>
      </Popover>
    </>
  );
}

export default TableFilters;
