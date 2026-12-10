import type { ReactNode } from 'react';
import type { MultiSelectOption } from '@/shared/ui/MultiSelectCombobox';
import { MultiSelectCombobox } from '@/shared/ui/MultiSelectCombobox';

export interface SingleSelectComboboxProps {
  value: string;
  options: MultiSelectOption<string>[];
  onValueChange: (value: string) => void;
  title: string;
  placeholder?: string;
  searchPlaceholder?: string;
  searchable?: boolean;
  clearable?: boolean;
  disabled?: boolean;
  error?: string | boolean | Error | null;
  className?: string;
  isLoading?: boolean;
  triggerVariant?: 'default' | 'tableFilter';
  triggerIcon?: ReactNode;
  triggerLabel?: ReactNode;
  search?: string;
  onSearchChange?: (search: string) => void;
  remoteSearch?: boolean;
  pagingMode?: 'infinite';
  hasNextPage?: boolean;
  isFetchingNextPage?: boolean;
  fetchNextPage?: () => void | Promise<unknown>;
  onOpenChange?: (open: boolean) => void;
}

/**
 * Variante canónica de selección única. Conserva el mismo contenedor,
 * navegación y búsqueda que los selectores de catálogo paginados.
 */
export function SingleSelectCombobox({
  value,
  options,
  onValueChange,
  title,
  placeholder = 'Seleccionar opción...',
  searchPlaceholder = 'Buscar opción...',
  searchable = true,
  clearable = false,
  disabled = false,
  error,
  className,
  isLoading = false,
  triggerVariant = 'default',
  triggerIcon,
  triggerLabel,
  search,
  onSearchChange,
  remoteSearch = false,
  pagingMode,
  hasNextPage = false,
  isFetchingNextPage = false,
  fetchNextPage,
  onOpenChange,
}: SingleSelectComboboxProps) {
  return <MultiSelectCombobox<string>
    value={[value]}
    options={options}
    onChange={values => onValueChange(values[0] ?? '')}
    title={title}
    placeholder={placeholder}
    searchPlaceholder={searchPlaceholder}
    searchable={searchable}
    clearable={clearable}
    showSelectAll={false}
    maxSelections={1}
    disabled={disabled}
    error={error}
    className={className}
    isLoading={isLoading}
    triggerVariant={triggerVariant}
    triggerIcon={triggerIcon}
    triggerLabel={triggerLabel}
    search={search}
    onSearchChange={onSearchChange}
    remoteSearch={remoteSearch}
    pagingMode={pagingMode}
    hasNextPage={hasNextPage}
    isFetchingNextPage={isFetchingNextPage}
    fetchNextPage={fetchNextPage}
    onOpenChange={onOpenChange}
  />;
}
