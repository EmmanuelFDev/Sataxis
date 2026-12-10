import { useMemo, useState } from 'react';
import { MultiSelectCombobox, type MultiSelectOption } from '@/shared/ui/MultiSelectCombobox';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import type { AgileEntityReference } from '../domain/agileCommon.types';
import { listAgileRoles } from '../../roles/api/agileRolesRepository';
import type { AgileStructureKind } from '../domain/agileStructureKind';
import type { EntityId } from '@/shared/entityId';
import { listAgileRoleConfigurations } from '../../role-configurations/api/agileRoleConfigurationsRepository';
import { agileSelectLabel } from '../domain/agileSelectPresentation';

interface AgileRolePickerItem extends AgileEntityReference {
  description: string;
}

function option(item: AgileRolePickerItem): MultiSelectOption<string> {
  return {
    value: item.id,
    label: agileSelectLabel(item),
    description: item.description,
  };
}

export interface AgileRolePickerProps {
  value: AgileEntityReference | null;
  onChange: (value: AgileEntityReference | null) => void;
  disabled?: boolean;
  error?: string;
  structureType?: AgileStructureKind;
  structureId?: EntityId | null;
  placeholder?: string;
}

export function AgileRolePicker({
  value,
  onChange,
  disabled = false,
  error,
  structureType,
  structureId,
  placeholder = 'Seleccionar Rol Agile',
}: AgileRolePickerProps) {
  const [search, setSearch] = useState('');
  const isScopedToStructure = Boolean(structureType && structureId);
  const query = useSelectorAppendQuery<AgileRolePickerItem, MultiSelectOption<string>>({
    queryKeyPrefix: isScopedToStructure
      ? [...DOMAIN_QUERIES.agileRoleConfigurations.keys.select, structureType, structureId]
      : [...DOMAIN_QUERIES.agileRoles.keys.select],
    fetchPage: async (page, pageSize, querySearch, signal) => {
      if (structureType && structureId) {
        const result = await listAgileRoleConfigurations({
          page,
          pageSize,
          search: querySearch,
          structureType,
          structureId,
        }, signal);
        return {
          ...result,
          items: result.items.map(item => ({
            id: item.agileRoleId,
            code: item.agileRoleCode,
            name: item.agileRoleName,
            description: `Configurado para ${item.structureName}`,
          })),
        };
      }
      const result = await listAgileRoles({ page, pageSize, search: querySearch }, signal);
      return {
        ...result,
        items: result.items.map(item => ({
          id: item.id,
          code: item.code,
          name: item.name,
          description: `${item.structureConfigurationCount} configuraciones`,
        })),
      };
    },
    mapToSelectorItem: option,
    pageSize: 20,
    search,
    enabled: !disabled && (!structureType || Boolean(structureId)),
    staleTime: DOMAIN_QUERIES.agileRoles.select.staleTime,
    gcTime: DOMAIN_QUERIES.agileRoles.select.gcTime,
  });
  const byId = useMemo(() => new Map(query.data.map(item => [item.id, item])), [query.data]);
  return (
    <MultiSelectCombobox<string>
      title="Rol Agile"
      value={value ? [value.id] : []}
      selectedOptions={value ? [{ value: value.id, label: agileSelectLabel(value) }] : []}
      options={query.items}
      onChange={ids => {
        const selected = ids[0] ? byId.get(ids[0]) : undefined;
        onChange(selected ? { id: selected.id, code: selected.code, name: selected.name } : null);
      }}
      placeholder={placeholder}
      searchPlaceholder="Buscar Rol Agile..."
      disabled={disabled}
      isLoading={query.isLoading}
      error={error ?? query.error}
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
      emptyCreateAction="agileRole"
    />
  );
}
