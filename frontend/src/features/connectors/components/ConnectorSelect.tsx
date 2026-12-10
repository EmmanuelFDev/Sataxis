import type { EntityId } from '@/shared/entityId';
import { MultiSelectCombobox, type MultiSelectOption } from '@/shared/ui/MultiSelectCombobox';
import { useEffect, useMemo, useState } from 'react';
import type { Connector } from '../connectorTypes';
import { useConnectorInfiniteQuery } from '../hooks/useConnectorInfiniteQuery';
import { normalizeSearchText } from '@/shared/utils/textSearch';

export interface ConnectorOptionItem {
  id: string;
  name: string;
  code?: string;
  platformId?: string;
}

export interface AvailableConnectorItem {
  connectorId: string;
  connectorName: string;
  connectorCode?: string;
  platformId?: string;
  badge?: string;
  tone?: 'default' | 'danger' | 'warning' | 'success';
  description?: string;
  targets?: {
    access?: unknown[];
  }[];
}

export interface ConnectorSelectProps {
  platformId?: string | null;
  value?: EntityId | string | (EntityId | string)[] | null;
  selectedOption?: Connector | ConnectorOptionItem | (Connector | ConnectorOptionItem)[] | null;
  onChange?: (connectorId: string, option?: Connector | ConnectorOptionItem) => void;
  onMultipleChange?: (connectorIds: string[]) => void;
  multiple?: boolean;
  maxVisibleTags?: number;
  disabled?: boolean;
  excludeIds?: (string | EntityId)[] | Set<string | EntityId>;
  availableConnectors?: AvailableConnectorItem[];
  error?: string | boolean | null;
  className?: string;
  name?: string;
  size?: 'sm' | 'md' | 'full';
  allowEmpty?: boolean;
  emptyLabel?: string;
  placeholder?: string;
  searchPlaceholder?: string;
  onOpenChange?: (isOpen: boolean) => void;
}

export function ConnectorSelect({
  platformId,
  value,
  selectedOption,
  onChange,
  onMultipleChange,
  multiple = false,
  maxVisibleTags,
  disabled = false,
  excludeIds,
  availableConnectors,
  error,
  className = '',
  name = 'connectorId',
  allowEmpty = true,
  emptyLabel = 'Seleccionar Conector',
  placeholder,
  searchPlaceholder = 'Buscar Conector...',
  onOpenChange,
}: ConnectorSelectProps) {
  const [search, setSearch] = useState('');
  const [cachedSelected, setCachedSelected] = useState<Connector | ConnectorOptionItem | null>(
    !multiple && selectedOption && !Array.isArray(selectedOption) ? selectedOption : null,
  );

  const selectedValues = useMemo<string[]>(() => {
    if (Array.isArray(value)) return value.map(String).filter(Boolean);
    if (value !== null && value !== undefined && value !== '') return [String(value)];
    return [];
  }, [value]);

  const stringValue = selectedValues[0] ?? '';

  const validAvailableConnectors = useMemo(() => {
    if (!availableConnectors) return undefined;
    return availableConnectors.filter((c) => {
      if ('targets' in c && Array.isArray(c.targets)) {
        if (c.targets.length === 0) return false;
        const totalAccesses = c.targets.reduce(
          (sum, t) => sum + ((t as { access?: unknown[] }).access ?? []).length,
          0,
        );
        return totalAccesses > 0;
      }
      return true;
    });
  }, [availableConnectors]);

  const {
    items: remoteItems,
    connectorMap,
    isLoading,
    error: queryError,
    hasNextPage,
    isFetchingNextPage,
    fetchNextPage,
    refetch,
  } = useConnectorInfiniteQuery({
    platformId,
    search,
    pageSize: 20,
    enabled: !disabled && !validAvailableConnectors,
  });

  useEffect(() => {
    if (multiple) return;
    if (selectedOption && !Array.isArray(selectedOption)) {
      setCachedSelected(selectedOption);
    } else if (stringValue && connectorMap.has(stringValue)) {
      setCachedSelected(connectorMap.get(stringValue) ?? null);
    } else if (stringValue && validAvailableConnectors) {
      const found = validAvailableConnectors.find((c) => String(c.connectorId) === stringValue);
      if (found) {
        setCachedSelected({
          id: found.connectorId,
          name: found.connectorName,
          code: found.connectorCode,
          platformId: found.platformId,
        });
      }
    } else if (!stringValue) {
      setCachedSelected(null);
    }
  }, [multiple, stringValue, selectedOption, connectorMap, validAvailableConnectors]);

  // Si se pasaron availableConnectors específicos, usarlos
  const staticItems = useMemo<MultiSelectOption<string>[]>(() => {
    if (!validAvailableConnectors) return [];
    const query = normalizeSearchText(search);
    const filtered = platformId
      ? validAvailableConnectors.filter((c) => !c.platformId || String(c.platformId) === String(platformId))
      : validAvailableConnectors;

    return filtered
      .filter((c) => {
        if (!query) return true;
        return (
          normalizeSearchText(c.connectorName).includes(query) ||
          (c.connectorCode && normalizeSearchText(c.connectorCode).includes(query)) ||
          (c.description && normalizeSearchText(c.description).includes(query))
        );
      })
      .map((c) => ({
        value: String(c.connectorId),
        label: c.connectorCode ? `${c.connectorName} (${c.connectorCode})` : c.connectorName,
        description: c.description ?? c.connectorCode,
        badge: c.badge,
        tone: c.tone,
      }));
  }, [validAvailableConnectors, platformId, search]);

  const rawItems = validAvailableConnectors ? staticItems : remoteItems;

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
    if (selectedValues.length === 0) return [];

    return selectedValues.map((val) => {
      const fromItems = rawItems.find((o) => String(o.value) === val);
      if (fromItems) return fromItems;

      if (!multiple && cachedSelected && String(cachedSelected.id) === val) {
        const code = 'code' in cachedSelected ? cachedSelected.code : undefined;
        return {
          value: val,
          label: code ? `${cachedSelected.name} (${code})` : (cachedSelected.name || val),
          description: code,
        };
      }

      const fromMap = connectorMap.get(val);
      if (fromMap) {
        return {
          value: val,
          label: fromMap.code ? `${fromMap.name} (${fromMap.code})` : (fromMap.name || val),
          description: fromMap.code,
        };
      }

      if (validAvailableConnectors) {
        const fromStatic = validAvailableConnectors.find((c) => String(c.connectorId) === val);
        if (fromStatic) {
          return {
            value: val,
            label: fromStatic.connectorCode
              ? `${fromStatic.connectorName} (${fromStatic.connectorCode})`
              : (fromStatic.connectorName || val),
            description: fromStatic.description ?? fromStatic.connectorCode,
            badge: fromStatic.badge,
            tone: fromStatic.tone,
          };
        }
      }

      return { value: val, label: val };
    });
  }, [selectedValues, rawItems, multiple, cachedSelected, connectorMap, validAvailableConnectors]);

  const effectivePlaceholder = placeholder ?? (allowEmpty ? emptyLabel : 'Seleccionar Conector');

  return (
    <MultiSelectCombobox<string>
      title={name}
      value={selectedValues}
      selectedOptions={effectiveSelectedOptions}
      options={availableItems}
      onChange={(newValues) => {
        if (multiple) {
          onMultipleChange?.(newValues);
          onChange?.(newValues[0] ?? '', undefined);
          return;
        }

        const chosenId = newValues[0] ?? '';
        const chosenOpt = availableItems.find((o) => String(o.value) === String(chosenId));

        let chosenItem: Connector | ConnectorOptionItem | undefined;
        if (chosenId) {
          chosenItem =
            connectorMap.get(chosenId) ||
            (cachedSelected && String(cachedSelected.id) === chosenId ? cachedSelected : undefined);

          if (!chosenItem && validAvailableConnectors) {
            const found = validAvailableConnectors.find((c) => String(c.connectorId) === chosenId);
            if (found) {
              chosenItem = {
                id: found.connectorId,
                name: found.connectorName,
                code: found.connectorCode,
                platformId: found.platformId,
              };
            }
          }

          if (!chosenItem && chosenOpt) {
            chosenItem = {
              id: chosenOpt.value,
              name: chosenOpt.label.replace(/\s*\([^)]*\)$/, '').trim() || chosenOpt.label,
              code: chosenOpt.description,
            };
          }
        }

        setCachedSelected(chosenItem ?? null);
        onChange?.(chosenId, chosenItem);
      }}
      placeholder={effectivePlaceholder}
      searchPlaceholder={searchPlaceholder}
      disabled={disabled}
      isLoading={isLoading}
      error={error ?? queryError}
      className={className}
      maxSelections={multiple ? undefined : 1}
      maxVisibleTags={maxVisibleTags}
      showSelectAll={false}
      remoteSearch={!validAvailableConnectors}
      search={search}
      onSearchChange={setSearch}
      onOpenChange={open => {
        onOpenChange?.(open);
        if (open && !validAvailableConnectors) void refetch();
      }}
      pagingMode={validAvailableConnectors ? undefined : 'infinite'}
      hasNextPage={validAvailableConnectors ? false : hasNextPage}
      isFetchingNextPage={validAvailableConnectors ? false : isFetchingNextPage}
      fetchNextPage={validAvailableConnectors ? undefined : fetchNextPage}
      emptyCreateAction={validAvailableConnectors ? undefined : 'connector'}
    />
  );
}

export default ConnectorSelect;
