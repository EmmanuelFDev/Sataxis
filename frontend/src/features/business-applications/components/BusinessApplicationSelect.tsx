import type { EntityId } from '@/shared/entityId';
import { MultiSelectCombobox } from '@/shared/ui/MultiSelectCombobox';
import type { TechnicalAccessScopeLookupItem } from '@/features/catalog/technicalAccessRepository';
import { useBusinessApplicationSelectCatalog } from '../hooks/useBusinessApplicationSelectCatalog';

export interface BusinessApplicationSelectProps {
  value?: EntityId | string | null;
  onChange: (applicationId: string, application?: TechnicalAccessScopeLookupItem) => void;
  disabled?: boolean;
  allowEmpty?: boolean;
  emptyLabel?: string;
  error?: string | boolean | null;
}

export function BusinessApplicationSelect({
  value,
  onChange,
  disabled = false,
  allowEmpty = true,
  emptyLabel = 'Sin aplicación específica',
  error,
}: BusinessApplicationSelectProps) {
  const selectedId = value ? String(value) : '';
  const catalog = useBusinessApplicationSelectCatalog(selectedId);
  const selectedOptions = selectedId
    ? catalog.options.filter(option => option.value === selectedId)
    : [];
  return (
    <MultiSelectCombobox<string>
      title="Aplicación"
      value={selectedId ? [selectedId] : []}
      selectedOptions={selectedOptions}
      options={catalog.options}
      onChange={(ids) => {
        const id = ids[0] ?? '';
        const item = catalog.data.find(candidate => candidate.id === id);
        onChange(id, item);
      }}
      placeholder={allowEmpty ? emptyLabel : 'Seleccionar Aplicación'}
      searchPlaceholder="Buscar aplicación..."
      disabled={disabled}
      isLoading={catalog.isLoading}
      isDebouncing={catalog.isDebouncing}
      error={error ?? catalog.error}
      maxSelections={1}
      showSelectAll={false}
      remoteSearch
      search={catalog.search}
      onSearchChange={catalog.setSearch}
      totalItems={catalog.total}
      pagingMode="infinite"
      onOpenChange={open => { if (open) void catalog.refetch(); }}
      hasNextPage={catalog.hasNextPage}
      isFetchingNextPage={catalog.isFetchingNextPage}
      fetchNextPage={catalog.fetchNextPage}
      emptyCreateAction="application"
    />
  );
}

export default BusinessApplicationSelect;
