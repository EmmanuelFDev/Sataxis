import { useMemo } from 'react';
import { AgileRolePicker } from '@/features/agile-governance/shared/components/AgileRolePicker';
import { AgileStructurePicker } from '@/features/agile-governance/shared/components/AgileStructurePicker';
import type { AgileEntityReference } from '@/features/agile-governance/shared/domain/agileCommon.types';
import { ListSelector, type ListSelectorItem } from '@/shared/ui/ItemListSelector';
import { StatusIndicatorPill } from '@/components/PriorityPill';
import type { AgileExpirationSourceOption, AgileExpirationSourceType } from "../agileExpirationPolicyTypes";
import { agileExpirationSourceLabels } from "../agileExpirationPolicyTypes";
import { useAgileExpirationSources } from '../hooks/useAgileExpirationSources';

export function AgileExpirationSourceSelector({ sourceType, selected, onChange }: {
  sourceType: AgileExpirationSourceType;
  selected: AgileExpirationSourceOption | null;
  onChange: (value: AgileExpirationSourceOption | null) => void;
}) {
  const catalog = useAgileExpirationSources(sourceType);
  const reference: AgileEntityReference | null = selected ? {
    id: selected.id,
    code: selected.detail,
    name: selected.name,
  } : null;
  const items = useMemo<ListSelectorItem[]>(() => catalog.options.map(item => ({
    id: String(item.id),
    name: item.name,
    secondaryText: item.detail,
    statusIndicator: <StatusIndicatorPill value={item.status} minimal={false} hideWhenActive />,
  })), [catalog.options]);
  const selectedItems = selected ? [{
    id: String(selected.id),
    name: selected.name,
    secondaryText: selected.detail,
    statusIndicator: <StatusIndicatorPill value={selected.status} minimal={false} hideWhenActive />,
  }] : [];

  const updateReference = (next: AgileEntityReference | null) => {
    onChange(next ? {
      id: next.id,
      name: next.name,
      detail: next.code,
      status: 'Activo',
    } : null);
  };

  if (sourceType === 'AgileTribe' || sourceType === 'AgileSquad') {
    return (
      <AgileStructurePicker
        kind={sourceType === 'AgileTribe' ? 'Tribe' : 'Squad'}
        value={reference}
        onChange={updateReference}
      />
    );
  }

  if (sourceType === 'AgileRole') {
    return <AgileRolePicker value={reference} onChange={updateReference} />;
  }

  return (
    <ListSelector
      label={agileExpirationSourceLabels[sourceType]}
      items={items}
      selectedItems={selectedItems}
      selectedIds={selected ? [String(selected.id)] : []}
      onSelectionChange={ids => {
        const next = catalog.options.find(item => String(item.id) === ids[0]);
        onChange(next ?? null);
      }}
      maxSelections={1}
      groupByCategory={false}
      remoteSearch
      search={catalog.search}
      onSearchChange={catalog.setSearch}
      searchPlaceholder={`Buscar ${agileExpirationSourceLabels[sourceType]}...`}
      pagination={{
        page: catalog.page,
        pageSize: catalog.pageSize,
        totalResults: catalog.total,
        onPageChange: catalog.setPage,
      }}
      isLoading={catalog.isLoading || catalog.isFetching}
      error={catalog.isError ? 'No se pudo consultar el catálogo seleccionado.' : null}
      variant="minimal"
      minHeight={180}
      maxHeight={300}
    />
  );
}
