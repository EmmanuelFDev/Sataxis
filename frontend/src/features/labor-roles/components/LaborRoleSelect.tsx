import type { EntityId } from '@/shared/entityId';
import { MultiSelectCombobox, type MultiSelectOption } from '@/shared/ui/MultiSelectCombobox';
import { useEffect, useMemo, useState } from 'react';
import { useLaborRoleInfiniteQuery } from '../hooks/useLaborRoleInfiniteQuery';
import type { LaborRoleOptionItem } from '../hooks/useLaborRoleOptionsQuery';

export type { LaborRoleOptionItem };

export interface LaborRoleSelectProps {
  value?: EntityId | string | null;
  selectedOption?: LaborRoleOptionItem | null;
  onChange: (laborRoleId: string, option?: LaborRoleOptionItem) => void;
  disabled?: boolean;
  excludeIds?: (string | EntityId)[] | Set<string | EntityId>;
  error?: string | boolean | null;
  className?: string;
  name?: string;
  size?: 'sm' | 'md' | 'full';
  allowEmpty?: boolean;
  emptyLabel?: string;
  placeholder?: string;
  searchPlaceholder?: string;
}

export function LaborRoleSelect({
  value,
  selectedOption,
  onChange,
  disabled = false,
  excludeIds,
  error,
  className = '',
  name = 'laborRoleId',
  allowEmpty = true,
  emptyLabel = 'Seleccionar rol laboral',
  placeholder,
  searchPlaceholder = 'Buscar rol laboral...',
}: LaborRoleSelectProps) {
  const [search, setSearch] = useState('');
  const [cachedSelected, setCachedSelected] = useState<LaborRoleOptionItem | null>(selectedOption ?? null);

  const stringValue = value !== null && value !== undefined && value !== '' ? String(value) : '';

  const {
    items,
    laborRoleMap,
    isLoading,
    error: queryError,
    hasNextPage,
    isFetchingNextPage,
    fetchNextPage,
    refetch,
  } = useLaborRoleInfiniteQuery({
    search,
    pageSize: 20,
    enabled: true,
  });

  // Mantener actualizado el item seleccionado cuando cambia desde afuera o desde la query
  useEffect(() => {
    if (selectedOption) {
      setCachedSelected(selectedOption);
    } else if (stringValue && laborRoleMap.has(stringValue)) {
      setCachedSelected(laborRoleMap.get(stringValue) ?? null);
    } else if (!stringValue) {
      setCachedSelected(null);
    }
  }, [stringValue, selectedOption, laborRoleMap]);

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

    const fromMap = laborRoleMap.get(stringValue);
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
  }, [stringValue, cachedSelected, laborRoleMap]);

  const excludeSet = useMemo(() => {
    if (!excludeIds) return null;
    if (excludeIds instanceof Set) {
      return new Set(Array.from(excludeIds).map(String));
    }
    return new Set(excludeIds.map(String));
  }, [excludeIds]);

  const availableItems = useMemo(() => {
    if (!excludeSet || excludeSet.size === 0) return items;
    return items.filter((opt) => !excludeSet.has(String(opt.value)));
  }, [items, excludeSet]);

  const effectivePlaceholder = placeholder ?? (allowEmpty ? emptyLabel : 'Seleccionar rol laboral');

  return (
    <MultiSelectCombobox<string>
      title={name}
      value={stringValue ? [stringValue] : []}
      selectedOptions={effectiveSelectedOptions}
      options={availableItems}
      onChange={(selectedValues) => {
        const chosenId = selectedValues[0] ?? '';
        const chosenOpt = availableItems.find((o) => String(o.value) === String(chosenId));
        const fallbackItem: LaborRoleOptionItem | undefined = chosenOpt
          ? {
            id: chosenOpt.value,
            name: chosenOpt.label.replace(/\s*\([^)]*\)$/, '').trim() || chosenOpt.label,
            code: chosenOpt.description,
          }
          : undefined;

        const chosenItem = chosenId
          ? laborRoleMap.get(chosenId) ||
          (cachedSelected && String(cachedSelected.id) === chosenId ? cachedSelected : undefined) ||
          fallbackItem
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
      emptyCreateAction="laborRole"
    />
  );
}

export default LaborRoleSelect;
