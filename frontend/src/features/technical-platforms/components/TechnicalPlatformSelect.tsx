import { useState, useMemo, useEffect } from 'react';
import { MultiSelectCombobox, type MultiSelectOption } from '@/shared/ui/MultiSelectCombobox';
import type { EntityId } from '@/shared/entityId';
import type { TechnicalPlatform } from '../api/technicalPlatformContracts';
import { useTechnicalPlatformInfiniteQuery } from '../hooks/useTechnicalPlatformInfiniteQuery';
import { normalizeSearchText } from '@/shared/utils/textSearch';

export interface TechnicalPlatformSelectProps {
  value?: EntityId | string | null;
  selectedOption?: TechnicalPlatform | { id: string; name: string; code?: string } | null;
  onChange: (platformId: string, option?: TechnicalPlatform | { id: string; name: string; code?: string }) => void;
  disabled?: boolean;
  excludeIds?: (string | EntityId)[] | Set<string | EntityId>;
  availablePlatforms?: { id: string; name: string; code?: string }[];
  error?: string | boolean | null;
  className?: string;
  name?: string;
  size?: 'sm' | 'md' | 'full';
  allowEmpty?: boolean;
  emptyLabel?: string;
  placeholder?: string;
  searchPlaceholder?: string;
}

export function TechnicalPlatformSelect({
  value,
  selectedOption,
  onChange,
  disabled = false,
  excludeIds,
  availablePlatforms,
  error,
  className = '',
  name = 'technicalPlatformId',
  allowEmpty = true,
  emptyLabel = 'Seleccionar Plataforma Técnica',
  placeholder,
  searchPlaceholder = 'Buscar Plataforma Técnica...',
}: TechnicalPlatformSelectProps) {
  const [search, setSearch] = useState('');
  const [cachedSelected, setCachedSelected] = useState<TechnicalPlatform | { id: string; name: string; code?: string } | null>(
    selectedOption ?? null,
  );

  const stringValue = value !== null && value !== undefined && value !== '' ? String(value) : '';

  const {
    items: remoteItems,
    platformMap,
    isLoading,
    error: queryError,
    hasNextPage,
    isFetchingNextPage,
    fetchNextPage,
    refetch,
  } = useTechnicalPlatformInfiniteQuery({
    search,
    pageSize: 20,
    enabled: !disabled && !availablePlatforms,
  });

  useEffect(() => {
    if (selectedOption) {
      setCachedSelected(selectedOption);
    } else if (stringValue && platformMap.has(stringValue)) {
      setCachedSelected(platformMap.get(stringValue) ?? null);
    } else if (stringValue && availablePlatforms) {
      const found = availablePlatforms.find((p) => String(p.id) === stringValue);
      if (found) setCachedSelected(found);
    } else if (!stringValue) {
      setCachedSelected(null);
    }
  }, [stringValue, selectedOption, platformMap, availablePlatforms]);

  // Si se pasaron availablePlatforms específicas, usarlas
  const staticItems = useMemo<MultiSelectOption<string>[]>(() => {
    if (!availablePlatforms) return [];
    const query = normalizeSearchText(search);
    return availablePlatforms
      .filter((p) => {
        if (!query) return true;
        return (
          normalizeSearchText(p.name).includes(query) ||
          (p.code && normalizeSearchText(p.code).includes(query))
        );
      })
      .map((p) => ({
        value: String(p.id),
        label: p.code ? `${p.name} (${p.code})` : p.name,
        description: p.code,
      }));
  }, [availablePlatforms, search]);

  const rawItems = availablePlatforms ? staticItems : remoteItems;

  const excludeSet = useMemo(() => {
    if (!excludeIds) return null;
    if (excludeIds instanceof Set) {
      return new Set(Array.from(excludeIds).map(String));
    }
    return new Set(excludeIds.map(String));
  }, [excludeIds]);

  const availableItems = useMemo(() => {
    if (!excludeSet || excludeSet.size === 0) return rawItems;
    return rawItems.filter((opt) => !excludeSet.has(String(opt.value)));
  }, [rawItems, excludeSet]);

  const effectiveSelectedOptions = useMemo<MultiSelectOption<string>[]>(() => {
    if (!stringValue) return [];

    if (cachedSelected && String(cachedSelected.id) === stringValue) {
      const code = 'code' in cachedSelected ? cachedSelected.code : undefined;
      return [
        {
          value: stringValue,
          label: code ? `${cachedSelected.name} (${code})` : cachedSelected.name,
          description: code,
        },
      ];
    }

    const fromMap = platformMap.get(stringValue);
    if (fromMap) {
      return [
        {
          value: stringValue,
          label: fromMap.code ? `${fromMap.name} (${fromMap.code})` : fromMap.name,
          description: fromMap.code,
        },
      ];
    }

    if (availablePlatforms) {
      const fromStatic = availablePlatforms.find((p) => String(p.id) === stringValue);
      if (fromStatic) {
        return [
          {
            value: stringValue,
            label: fromStatic.code ? `${fromStatic.name} (${fromStatic.code})` : fromStatic.name,
            description: fromStatic.code,
          },
        ];
      }
    }

    return [{ value: stringValue, label: stringValue }];
  }, [stringValue, cachedSelected, platformMap, availablePlatforms]);

  const effectivePlaceholder = placeholder ?? (allowEmpty ? emptyLabel : 'Seleccionar Plataforma Técnica');

  return (
    <MultiSelectCombobox<string>
      title={name === 'technicalPlatformId' ? 'Plataforma técnica' : name}
      value={stringValue ? [stringValue] : []}
      selectedOptions={effectiveSelectedOptions}
      options={availableItems}
      onChange={(selectedValues) => {
        const chosenId = selectedValues[0] ?? '';
        const chosenOpt = availableItems.find((o) => String(o.value) === String(chosenId));

        let chosenItem: TechnicalPlatform | { id: string; name: string; code?: string } | undefined;
        if (chosenId) {
          chosenItem =
            platformMap.get(chosenId) ||
            availablePlatforms?.find((p) => String(p.id) === chosenId) ||
            (cachedSelected && String(cachedSelected.id) === chosenId ? cachedSelected : undefined);

          if (!chosenItem && chosenOpt) {
            chosenItem = {
              id: chosenOpt.value,
              name: chosenOpt.label.replace(/\s*\([^)]*\)$/, '').trim() || chosenOpt.label,
              code: chosenOpt.description,
            };
          }
        }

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
      remoteSearch={!availablePlatforms}
      search={search}
      onSearchChange={setSearch}
      pagingMode={availablePlatforms ? undefined : 'infinite'}
      hasNextPage={availablePlatforms ? false : hasNextPage}
      isFetchingNextPage={availablePlatforms ? false : isFetchingNextPage}
      fetchNextPage={availablePlatforms ? undefined : fetchNextPage}
      onOpenChange={open => { if (open && !availablePlatforms) void refetch(); }}
      emptyCreateAction={availablePlatforms ? undefined : 'technicalPlatform'}
    />
  );
}

export default TechnicalPlatformSelect;
