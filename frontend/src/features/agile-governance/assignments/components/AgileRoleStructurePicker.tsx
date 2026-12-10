import { useMemo, useState } from 'react';
import type { EntityId } from '@/shared/entityId';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import { MultiSelectCombobox, type MultiSelectOption } from '@/shared/ui/MultiSelectCombobox';
import { listAgileRoleConfigurations } from '../../role-configurations/api/agileRoleConfigurationsRepository';
import type {
  AgileRoleConfigurationStructureReference,
  AgileRoleConfigurationSummary,
} from '../../role-configurations/domain/agileRoleConfiguration.types';

interface AgileRoleStructureOption extends AgileRoleConfigurationStructureReference {
  optionId: string;
}

function optionId(item: Pick<AgileRoleConfigurationSummary, 'structureType' | 'structureId'>) {
  return `${item.structureType}:${item.structureId}`;
}

function toOption(item: AgileRoleStructureOption): MultiSelectOption<string> {
  return {
    value: item.optionId,
    label: `${item.structureType} · ${item.name}`,
    description: item.code || 'Estructura configurada para el Rol Agile',
  };
}

export function AgileRoleStructurePicker({
  agileRoleId,
  value,
  onChange,
  disabled = false,
}: {
  agileRoleId: EntityId;
  value: AgileRoleConfigurationStructureReference | null;
  onChange: (value: AgileRoleConfigurationStructureReference | null) => void;
  disabled?: boolean;
}) {
  const [search, setSearch] = useState('');
  const query = useSelectorAppendQuery<AgileRoleStructureOption, MultiSelectOption<string>>({
    queryKeyPrefix: [
      ...DOMAIN_QUERIES.agileRoleConfigurations.keys.select,
      'by-agile-role',
      String(agileRoleId),
    ],
    fetchPage: async (page, pageSize, querySearch, signal) => {
      const result = await listAgileRoleConfigurations({
        page,
        pageSize,
        search: querySearch,
        agileRoleId,
        status: 'Activo',
      }, signal);
      return {
        ...result,
        items: result.items.map(item => ({
          optionId: optionId(item),
          id: item.structureId,
          code: '',
          name: item.structureName,
          structureType: item.structureType,
        })),
      };
    },
    mapToSelectorItem: toOption,
    getItemId: item => item.optionId,
    pageSize: 20,
    search,
    enabled: !disabled && Boolean(agileRoleId),
    staleTime: DOMAIN_QUERIES.agileRoleConfigurations.select.staleTime,
    gcTime: DOMAIN_QUERIES.agileRoleConfigurations.select.gcTime,
  });
  const byOptionId = useMemo(
    () => new Map(query.data.map(item => [item.optionId, item])),
    [query.data],
  );
  const selectedOptionId = value ? `${value.structureType}:${value.id}` : '';

  return (
    <MultiSelectCombobox<string>
      title="Estructura Agile"
      value={selectedOptionId ? [selectedOptionId] : []}
      selectedOptions={value ? [{
        value: selectedOptionId,
        label: `${value.structureType} · ${value.name}`,
      }] : []}
      options={query.items}
      onChange={ids => {
        const selected = ids[0] ? byOptionId.get(ids[0]) : undefined;
        onChange(selected ? {
          id: selected.id,
          code: selected.code,
          name: selected.name,
          structureType: selected.structureType,
        } : null);
      }}
      placeholder="Seleccionar estructura configurada"
      searchPlaceholder="Buscar estructura..."
      disabled={disabled}
      isLoading={query.isLoading}
      error={query.error}
      maxSelections={1}
      showSelectAll={false}
      remoteSearch
      search={search}
      onSearchChange={setSearch}
      pagingMode="infinite"
      onOpenChange={open => { if (open) void query.refetch(); }}
      hasNextPage={query.hasNextPage}
      isFetchingNextPage={query.isFetchingNextPage}
      fetchNextPage={query.fetchNextPage}
      emptyCreateAction="roleConfiguration"
    />
  );
}
