import type { EntityId } from '@/shared/entityId';
import { MultiSelectCombobox, type MultiSelectOption } from '@/shared/ui/MultiSelectCombobox';
import { BriefcaseBusiness } from 'lucide-react';
import { useEffect, useMemo, useState } from 'react';
import { usePositionInfiniteQuery } from '../hooks/usePositionInfiniteQuery';
import type { PositionOptionItem } from '../hooks/usePositionOptionsQuery';

export type { PositionOptionItem };

export interface PositionSelectProps {
  value?: EntityId | string | null;
  selectedOption?: PositionOptionItem | null;
  organizationUnitId?: EntityId | string | null;
  onChange: (positionId: string, option?: PositionOptionItem) => void;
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
  variant?: 'form' | 'tableFilter';
}

export function PositionSelect({
  value,
  selectedOption,
  organizationUnitId,
  onChange,
  disabled = false,
  excludeIds,
  error,
  className = '',
  name = 'positionId',
  allowEmpty = true,
  emptyLabel = 'Seleccionar puesto',
  placeholder,
  searchPlaceholder = 'Buscar puesto...',
  variant = 'form',
}: PositionSelectProps) {
  const [search, setSearch] = useState('');
  const [cachedSelected, setCachedSelected] = useState<PositionOptionItem | null>(selectedOption ?? null);

  const stringValue = value !== null && value !== undefined && value !== '' ? String(value) : '';

  const {
    items,
    positionMap,
    isLoading,
    error: queryError,
    hasNextPage,
    isFetchingNextPage,
    fetchNextPage,
    refetch,
  } = usePositionInfiniteQuery({
    organizationUnitId,
    search,
    pageSize: 20,
    enabled: !disabled,
  });

  // Mantener actualizado el item seleccionado cuando cambia desde afuera o desde la query
  useEffect(() => {
    if (selectedOption) {
      setCachedSelected(selectedOption);
    } else if (stringValue && positionMap.has(stringValue)) {
      setCachedSelected(positionMap.get(stringValue) ?? null);
    } else if (!stringValue) {
      setCachedSelected(null);
    }
  }, [stringValue, selectedOption, positionMap]);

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

    const fromMap = positionMap.get(stringValue);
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
  }, [stringValue, cachedSelected, positionMap]);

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

  const effectivePlaceholder = placeholder ?? (allowEmpty ? emptyLabel : 'Seleccionar puesto');

  return (
    <MultiSelectCombobox<string>
      title={name}
      value={stringValue ? [stringValue] : []}
      selectedOptions={effectiveSelectedOptions}
      options={availableItems}
      onChange={(selectedValues) => {
        const chosenId = selectedValues[0] ?? '';
        const chosenItem = chosenId
          ? positionMap.get(chosenId) || (cachedSelected && String(cachedSelected.id) === chosenId ? cachedSelected : undefined)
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
      triggerVariant={variant === 'tableFilter' ? 'tableFilter' : 'default'}
      triggerIcon={variant === 'tableFilter' ? <BriefcaseBusiness /> : undefined}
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
      emptyCreateAction={variant === 'tableFilter' ? undefined : 'position'}
    />
  );
}

export default PositionSelect;
