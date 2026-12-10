import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import { MultiSelectCombobox, type MultiSelectOption } from '@/shared/ui/MultiSelectCombobox';
import { listOrganizationUnitOptions } from '../../api/organizationUnitsRepository';
import type { OrganizationUnitOption } from '../../api/organizationUnitSchemas';
import { useResourcePermission } from '@/features/auth/AuthContext';

export function OrganizationUnitOptionSelect({ kind, value, currentUnitId, disabled, error, onChange }: {
  kind: 'types' | 'parents'; value: EntityId | null; currentUnitId?: EntityId;
  disabled?: boolean; error?: string; onChange: (id: EntityId | null) => void;
}) {
  const [search,setSearch] = useState('');
  const [cached,setCached] = useState<OrganizationUnitOption | null>(null);
  const canReadTypes = useResourcePermission('OrganizationUnitType.Read');
  const canCreateTypes = useResourcePermission('OrganizationUnitType.Create');
  const canRead = kind !== 'types' || canReadTypes;
  const prefix = [...(kind === 'types' ? DOMAIN_QUERIES.organizationUnitTypes.keys.domain : DOMAIN_QUERIES.organizationUnits.keys.domain),
    'options',kind,currentUnitId ?? null];
  const selected = useQuery({ queryKey: [...prefix,'selected',value], enabled: canRead && Boolean(value),
    queryFn: async ({ signal }) => (await listOrganizationUnitOptions(kind,1,1,'',currentUnitId,value!, signal)).items[0] ?? null });
  const query = useSelectorAppendQuery<OrganizationUnitOption,MultiSelectOption<string>>({
    queryKeyPrefix: prefix, pageSize: 20, search, enabled: canRead && !disabled,
    fetchPage: (page,size,term, signal) => listOrganizationUnitOptions(kind,page,size,term,currentUnitId, undefined, signal),
    mapToSelectorItem: item => ({ value:item.id, label:`${item.name} · ${item.code}`,
      disabled:kind === 'types' && item.status === 'Inactive' }),
    staleTime: DOMAIN_QUERIES.organizationUnits.select.staleTime,
    gcTime: DOMAIN_QUERIES.organizationUnits.select.gcTime,
  });
  const current = canRead ? [selected.data,cached,...query.data].find(item => item?.id === value) : undefined;
  const placeholder = kind === 'types' ? 'Seleccionar tipo' : 'Sin unidad superior';
  return <MultiSelectCombobox<string> title={kind === 'types' ? 'Tipo de unidad' : 'Unidad superior'}
    value={value ? [value] : []} selectedOptions={value ? [{ value,
      label:current ? `${current.name} · ${current.code}${kind === 'types' && current.status === 'Inactive' ? ' (inactivo)' : ''}` : 'Elemento seleccionado' }] : []}
    options={canRead ? query.items : []} maxSelections={1} showSelectAll={false} placeholder={placeholder}
    searchPlaceholder={kind === 'types' ? 'Buscar tipo...' : 'Buscar unidad superior...'} disabled={disabled || !canRead}
    error={error ?? query.error ?? (selected.isError ? 'No se pudo cargar el elemento seleccionado.' : undefined)}
    remoteSearch search={search} onSearchChange={setSearch} isLoading={query.isLoading}
    pagingMode="infinite" hasNextPage={query.hasNextPage} isFetchingNextPage={query.isFetchingNextPage}
    fetchNextPage={query.fetchNextPage} onOpenChange={open => { if (open && canRead) { void query.refetch(); if (value) void selected.refetch(); } }}
    emptyCreateAction={kind === 'parents' ? 'organizationUnit' : canRead && canCreateTypes ? 'organizationUnitType' : undefined}
    onChange={values => { const id = values[0] ?? null; setCached(query.data.find(item => item.id === id) ?? null); onChange(id); }} />;
}
