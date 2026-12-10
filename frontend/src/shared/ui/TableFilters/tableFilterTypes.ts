import type { ReactNode } from 'react';

export interface TableFilterOption {
  value: string;
  label: string;
  description?: string;
  group?: string;
  icon?: ReactNode;
}

interface BaseTableFilterDefinition {
  id: string;
  label: string;
  icon?: ReactNode;
  disabled?: boolean;
  group?: 'configuration' | 'additional';
  /** Agrupa filtros secundarios relacionados dentro de Filtros adicionales. */
  section?: string;
  /** Muestra un buscador fijo sobre la lista de opciones. */
  buscador?: boolean;
  /** Valor controlado para búsquedas remotas. Si se omite, el filtrado es local. */
  searchValue?: string;
  /** Permite que el consumidor consulte las opciones en backend. */
  onSearchChange?: (value: string) => void;
  searchPlaceholder?: string;
  /** Carga de la primera página o de una nueva búsqueda remota. */
  isLoading?: boolean;
  /** Paginación remota acumulativa para catálogos extensos. */
  hasNextPage?: boolean;
  isFetchingNextPage?: boolean;
  fetchNextPage?: () => void | Promise<unknown>;
  /** Permite habilitar catálogos remotos sólo mientras sus opciones son visibles. */
  onOpenChange?: (open: boolean) => void;
}

export interface SingleSelectTableFilterDefinition extends BaseTableFilterDefinition {
  kind: 'single-select';
  value: string;
  emptyValue: string;
  /** Permite mostrar la opción vacía dentro del menú para limpiar sin depender de la píldora activa. */
  showEmptyOption?: boolean;
  options: readonly TableFilterOption[];
  onValueChange: (value: string) => void;
}

export interface MultiSelectTableFilterDefinition extends BaseTableFilterDefinition {
  kind: 'multi-select';
  values: readonly string[];
  options: readonly TableFilterOption[];
  onValuesChange: (values: string[]) => void;
}

export interface TableFilterDateRangeValue {
  from: string;
  to: string;
}

export interface DateRangeTableFilterPreset {
  id: string;
  label: string;
  value: TableFilterDateRangeValue;
}

export interface DateRangeTableFilterDefinition extends BaseTableFilterDefinition {
  kind: 'date-range';
  value: TableFilterDateRangeValue;
  onValueChange: (value: TableFilterDateRangeValue) => void;
  presets?: readonly DateRangeTableFilterPreset[];
  customLabel?: string;
  modalTitle?: string;
  modalSubtitle?: string;
}

export interface TextTableFilterDefinition extends BaseTableFilterDefinition {
  kind: 'text';
  value: string;
  onValueChange: (value: string) => void;
  placeholder?: string;
}

export type TableFilterDefinition =
  | SingleSelectTableFilterDefinition
  | MultiSelectTableFilterDefinition
  | DateRangeTableFilterDefinition
  | TextTableFilterDefinition;

export function isTableFilterActive(filter: TableFilterDefinition): boolean {
  if (filter.kind === 'single-select') {
    return filter.value !== filter.emptyValue;
  }

  if (filter.kind === 'multi-select') {
    return filter.values.length > 0;
  }

  if (filter.kind === 'date-range') return Boolean(filter.value.from || filter.value.to);
  return Boolean(filter.value.trim());
}

export function getTableFilterDisplayValue(filter: TableFilterDefinition): string {
  if (filter.kind === 'single-select') {
    return filter.options.find(option => option.value === filter.value)?.label ?? filter.value;
  }

  if (filter.kind === 'multi-select') {
    return filter.values
      .map(value => filter.options.find(option => option.value === value)?.label ?? value)
      .join(', ');
  }

  if (filter.kind === 'text') return filter.value;
  const preset = filter.presets?.find(item => item.value.from === filter.value.from && item.value.to === filter.value.to);
  if (preset && (filter.value.from || filter.value.to)) return preset.label;
  const from = formatDate(filter.value.from);
  const to = formatDate(filter.value.to);
  if (from && to) return from === to ? from : `${from} – ${to}`;
  if (from) return `Desde ${from}`;
  if (to) return `Hasta ${to}`;
  return '';
}

export function clearTableFilter(filter: TableFilterDefinition): void {
  if (filter.kind === 'single-select') {
    filter.onValueChange(filter.emptyValue);
    return;
  }


  if (filter.kind === 'multi-select') {
    filter.onValuesChange([]);
    return;
  }

  if (filter.kind === 'date-range') filter.onValueChange({ from: '', to: '' });
  else filter.onValueChange('');
}

function formatDate(value: string): string {
  const [year, month, day] = value.split('-').map(Number);
  if (!year || !month || !day) return value;
  return new Intl.DateTimeFormat('es-AR', {
    day: '2-digit',
    month: '2-digit',
    year: 'numeric',
  }).format(new Date(year, month - 1, day));
}
