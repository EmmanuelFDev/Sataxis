import type { EntityId } from '@/shared/entityId';
import { MultiSelectCombobox, type MultiSelectOption } from '@/shared/ui/MultiSelectCombobox';
import { useEffect, useMemo, useState } from 'react';
import { useOrganizationUnitInfiniteQuery } from '../../hooks/useOrganizationUnitInfiniteQuery';
import type { OrganizationUnitOptionItem } from '../../hooks/useOrganizationUnitOptionsQuery';

export type { OrganizationUnitOptionItem };

export interface OrganizationUnitSelectProps {
  value?: EntityId | string | null;
  selectedOption?: OrganizationUnitOptionItem | null;
  onChange: (organizationUnitId: string, option?: OrganizationUnitOptionItem) => void;
  disabled?: boolean;
  error?: string | boolean | null;
  className?: string;
  name?: string;
  size?: 'sm' | 'md' | 'full';
  allowEmpty?: boolean;
  emptyLabel?: string;
  placeholder?: string;
  searchPlaceholder?: string;
}

export function OrganizationUnitSelect({
  value,
  selectedOption,
  onChange,
  disabled = false,
  error,
  className = '',
  name = 'organizationUnitId',
  allowEmpty = true,
  emptyLabel = 'Seleccionar unidad organizativa',
  placeholder,
  searchPlaceholder = 'Buscar unidad organizativa...',
}: OrganizationUnitSelectProps) {
  const [search, setSearch] = useState('');
  const [cachedSelected, setCachedSelected] = useState<OrganizationUnitOptionItem | null>(selectedOption ?? null);

  const stringValue = value !== null && value !== undefined && value !== '' ? String(value) : '';

  const {
    items,
    unitMap,
    isLoading,
    error: queryError,
    hasNextPage,
    isFetchingNextPage,
    fetchNextPage,
    refetch,
  } = useOrganizationUnitInfiniteQuery({
    search,
    pageSize: 20,
    enabled: true,
  });

  // Mantener actualizado el item seleccionado cuando cambia desde afuera o desde la query
  useEffect(() => {
    if (selectedOption) {
      setCachedSelected(selectedOption);
    } else if (stringValue && unitMap.has(stringValue)) {
      setCachedSelected(unitMap.get(stringValue) ?? null);
    } else if (!stringValue) {
      setCachedSelected(null);
    }
  }, [stringValue, selectedOption, unitMap]);

  const effectiveSelectedOptions = useMemo<MultiSelectOption<string>[]>(() => {
    if (!stringValue) return [];

    if (cachedSelected && String(cachedSelected.id) === stringValue) {
      return [
        {
          value: stringValue,
          label: cachedSelected.name,
          description: cachedSelected.code,
        },
      ];
    }

    const fromMap = unitMap.get(stringValue);
    if (fromMap) {
      return [
        {
          value: stringValue,
          label: fromMap.name,
          description: fromMap.code,
        },
      ];
    }

    return [{ value: stringValue, label: stringValue }];
  }, [stringValue, cachedSelected, unitMap]);

  const effectivePlaceholder = placeholder ?? (allowEmpty ? emptyLabel : 'Seleccionar unidad organizativa');

  return (
    <MultiSelectCombobox<string>
      title={name}
      value={stringValue ? [stringValue] : []}
      selectedOptions={effectiveSelectedOptions}
      options={items}
      onChange={(selectedValues) => {
        const chosenId = selectedValues[0] ?? '';
        const chosenItem = chosenId
          ? unitMap.get(chosenId) || (cachedSelected && String(cachedSelected.id) === chosenId ? cachedSelected : undefined)
          : undefined;

        setCachedSelected(chosenItem ?? null);
        onChange(chosenId, chosenItem);
      }}
      placeholder={effectivePlaceholder}
      searchPlaceholder={searchPlaceholder}
      disabled={disabled}
      isLoading={isLoading}
      error={error ?? queryError}
      className={className}
      maxSelections={1}
      showSelectAll={false}
      remoteSearch
      search={search}
      onSearchChange={setSearch}
      pagingMode="infinite"
      onOpenChange={open => { if (open) void refetch(); }}
      hasNextPage={hasNextPage}
      isFetchingNextPage={isFetchingNextPage}
      fetchNextPage={fetchNextPage}
      emptyCreateAction="organizationUnit"
    />
  );
}

export default OrganizationUnitSelect;
