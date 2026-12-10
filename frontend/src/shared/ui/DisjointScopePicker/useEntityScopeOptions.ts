import type { EnterpriseLookupItem } from '@/features/catalog/enterpriseLookupModel';
import type { ScopeDimensionValue } from '@/features/catalog/EnterpriseLookupPicker';
import { certificationProcessApi } from '@/features/certification-process/services/certificationProcessApi';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import { useDebouncedValue } from '@/hooks/useDebouncedValue';
import { queryErrorNotification } from '@/shared/query/queryErrorNotification';
import type { EntityId } from '@/shared/entityId';
import type { MultiSelectOption } from '@/shared/ui/MultiSelectCombobox';
import { useMemo, useState } from 'react';
import { t } from '@/utils/display';

export type DimensionType =
  | 'Company'
  | 'OrganizationUnit'
  | 'Position'
  | 'LaborRole'
  | 'Person'
  | 'TechnicalPlatform'
  | 'Application'
  | 'Connector'
  | 'TechnicalRole'
  | 'TechnicalPermission'
  | 'Tribe'
  | 'Squad'
  | 'Chapter'
  | 'Guild'
  | 'AgileRole';

export interface UseEntityScopeOptionsParams {
  dimensionType: DimensionType;
  previousDimensions?: ScopeDimensionValue[];
  /** Indica si el selector/modal está abierto para consultar bajo demanda */
  isOpen?: boolean;
}

export interface EntityScopeOptionsResult {
  entityName: string;
  items: EnterpriseLookupItem[];
  options: MultiSelectOption<EntityId>[];
  isLoading: boolean;
  isDebouncing: boolean;
  error?: Error | null;
  search: string;
  setSearch: (search: string) => void;
  total: number;
  hasNextPage: boolean;
  isFetchingNextPage: boolean;
  fetchNextPage: () => Promise<void>;
}

const ENTITY_NAMES: Record<DimensionType, string> = {
  Company: 'empresas',
  OrganizationUnit: 'unidades organizativas',
  Position: 'puestos de trabajo',
  LaborRole: 'roles laborales',
  Person: 'identidades',
  TechnicalPlatform: 'plataformas técnicas',
  Application: 'aplicaciones',
  Connector: 'conectores',
  TechnicalRole: 'roles técnicos',
  TechnicalPermission: 'permisos técnicos',
  Tribe: 'tribes',
  Squad: 'squads',
  Chapter: 'chapters',
  Guild: 'guilds',
  AgileRole: 'roles agile',
};

const PAGE_SIZE = 30;

/**
 * Hook de Dominio para resolver opciones de alcance por tipo de entidad con
 * búsqueda remota con debounce y páginas acumuladas bajo demanda por scroll.
 * y filtrado encadenado considerando previousDimensions activas.
 * Solo consulta cuando el selector está abierto (isOpen), reiniciando en página 1 y refrescando datos.
 */
export function useEntityScopeOptions(
  params: DimensionType | UseEntityScopeOptionsParams
): EntityScopeOptionsResult {
  const { dimensionType, previousDimensions, isOpen = true } =
    typeof params === 'string'
      ? { dimensionType: params, previousDimensions: undefined, isOpen: true }
      : params;

  const [search, setSearch] = useState('');
  const debouncedSearch = useDebouncedValue(search, 300);
  const isDebouncing = search !== debouncedSearch;

  // Filtrar estrictamente solo dimensiones previas con selecciones activas (ids > 0)
  const activePreviousDimensions = useMemo(() => {
    if (!previousDimensions || previousDimensions.length === 0) return undefined;
    const filtered = previousDimensions.filter((d) => d.ids && d.ids.length > 0);
    return filtered.length > 0 ? filtered : undefined;
  }, [previousDimensions]);

  // Serialización de previousDimensions activas para clave de query y comparación estable
  const previousDimensionsKey = useMemo(() => {
    if (!activePreviousDimensions || activePreviousDimensions.length === 0) return null;
    return JSON.stringify(activePreviousDimensions);
  }, [activePreviousDimensions]);

  const trimmedDebounced = debouncedSearch.trim();
  const query = useSelectorAppendQuery<EnterpriseLookupItem, MultiSelectOption<EntityId>>({
    queryKeyPrefix: DOMAIN_QUERIES.certificationCampaigns.keys.scopeOptionsList(dimensionType, previousDimensionsKey),
    fetchPage: (page, pageSize, querySearch, signal) =>
      certificationProcessApi.fetchScopeOptions(
        {
          type: dimensionType,
          search: querySearch || undefined,
          page,
          pageSize,
          previousDimensions: activePreviousDimensions,
        }, signal
      ),
    mapToSelectorItem: item => ({
      value: item.id, label: item.name, description: item.secondary,
      badge: t(item.status), group: item.kind,
    }),
    pageSize: PAGE_SIZE,
    search: trimmedDebounced,
    enabled: isOpen && !isDebouncing,
    staleTime: DOMAIN_QUERIES.certificationCampaigns.list.staleTime,
    gcTime: DOMAIN_QUERIES.certificationCampaigns.list.gcTime,
    meta: queryErrorNotification('No se pudieron actualizar las opciones del alcance de certificación.'),
  });

  return {
    entityName: ENTITY_NAMES[dimensionType] || 'elementos',
    items: isDebouncing ? [] : query.data,
    options: isDebouncing ? [] : query.items,
    isLoading: query.isLoading,
    isDebouncing,
    error: query.error,
    search,
    setSearch,
    total: query.total,
    hasNextPage: !isDebouncing && query.hasNextPage,
    isFetchingNextPage: query.isFetchingNextPage,
    fetchNextPage: query.fetchNextPage,
  };
}
