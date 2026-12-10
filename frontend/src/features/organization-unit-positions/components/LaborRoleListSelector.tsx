import { SELECTOR_REFRESH_OPTIONS } from '@/shared/constants/queryKeys';
import { useCallback, useEffect, useMemo, useState } from 'react';
import { ShieldCheck } from 'lucide-react';
import { useQuery } from '@tanstack/react-query';
import { useSelectorAppendQuery } from '@/shared/hooks/useSelectorAppendQuery';
import {
  ListSelector,
  type ListSelectorItem,
  type SelectorPaginationMode,
  PopoverModal,
  SelectorTriggerCard,
} from '@/shared/ui/ItemListSelector';
import { entityNavigationTarget } from '@/shared/navigation/entityListNavigation';
import { listLaborRoles } from '@/features/labor-roles';
import { createWorkerPendingState } from '@/shared/ui/WorkerPill';
import { governedOperationPagedQueryMeta } from '@/shared/governed-operations/governedOperationQuery';
import type { LaborRoleListItem } from '@/features/labor-roles';
import type { PagedResult } from '@/services/api';

export interface LaborRoleListSelectorProps {
  selectedIds: string[];
  selectedItems?: ListSelectorItem[];
  onSelectionChange: (ids: string[]) => void;
  withModal?: boolean;
  trigger?: React.ReactNode;
  open?: boolean;
  onOpenChange?: (open: boolean) => void;
  disabled?: boolean;
  readOnly?: boolean;
  required?: boolean;
  maxHeight?: string | number;
  minHeight?: string | number;
  pageSize?: number;
  paginationMode?: SelectorPaginationMode;
  label?: string;
  title?: string;
  subtitle?: string;
  maxSelections?: number;
  disabledIds?: string[];
  disabledReason?: string;
  workerPendingIds?: string[];
}

export function ensureLaborRoleNavigation(item: ListSelectorItem): ListSelectorItem {
  if (!item.id || item.navigationTargets?.length) return item;
  return {
    ...item,
    navigationTargets: [entityNavigationTarget('laborRole', item.id)],
  };
}

export function laborRoleToItem(role: { id?: string | number; name?: string; code?: string }): ListSelectorItem {
  const id = String(role.id ?? '');
  return ensureLaborRoleNavigation({
    id,
    name: role.name || id,
    secondaryText: role.code || 'Rol laboral',
    category: 'Rol Laboral',
  });
}

export function applyLaborRoleAvailability(
  item: ListSelectorItem,
  workerPendingIds?: string[],
  disabledIds?: string[],
  disabledReason?: string,
): ListSelectorItem {
  if (workerPendingIds?.includes(item.id)) {
    return {
      ...item,
      ...createWorkerPendingState({
        label: 'Desasignación pendiente',
        message: 'La asignación continúa vigente hasta que el Worker procese la desasignación.',
      }),
    };
  }

  if (disabledIds?.includes(item.id)) {
    return {
      ...item,
      disabled: true,
      disabledReason: disabledReason ?? 'No disponible',
    };
  }

  return item;
}

/**
 * Cuerpo interno del selector de roles laborales con scroll infinito por defecto.
 * Reutilizado sin duplicar marcado tanto en modo inline como dentro del PopoverModal.
 */
export function LaborRoleListBody({
  label,
  required = false,
  disabled = false,
  readOnly = false,
  selectedIds,
  selectedItems,
  onSelectionChange,
  maxHeight,
  minHeight,
  pageSize = 20,
  paginationMode = 'infinite',
  maxSelections,
  disabledIds,
  disabledReason,
  workerPendingIds,
}: {
  label?: string;
  required?: boolean;
  disabled?: boolean;
  readOnly?: boolean;
  selectedIds: string[];
  selectedItems?: ListSelectorItem[];
  onSelectionChange: (ids: string[]) => void;
  maxHeight?: string | number;
  minHeight?: string | number;
  pageSize?: number;
  paginationMode?: SelectorPaginationMode;
  maxSelections?: number;
  disabledIds?: string[];
  disabledReason?: string;
  workerPendingIds?: string[];
}) {
  const [search, setSearch] = useState('');
  const [page, setPage] = useState(1);

  const mapRole = useCallback(
    (role: { id?: string | number; name?: string; code?: string }) =>
      applyLaborRoleAvailability(
        laborRoleToItem(role),
        workerPendingIds,
        disabledIds,
        disabledReason,
      ),
    [disabledIds, disabledReason, workerPendingIds],
  );

  const paginatedQuery = useQuery({
    ...SELECTOR_REFRESH_OPTIONS,
    meta: governedOperationPagedQueryMeta<LaborRoleListItem, PagedResult<LaborRoleListItem>>('LaborRole'),
    queryKey: ['labor-roles', 'list-selector', 'paginated', page, pageSize, search],
    queryFn: ({ signal }) => listLaborRoles(page, pageSize, search || '', undefined, signal),
    enabled: paginationMode === 'paginated',
    staleTime: SELECTOR_REFRESH_OPTIONS.staleTime,
    gcTime: 300_000,
  });

  const appendQuery = useSelectorAppendQuery({
    queryKeyPrefix: ['labor-roles', 'list-selector', 'infinite'],
    meta: governedOperationPagedQueryMeta<LaborRoleListItem, PagedResult<LaborRoleListItem>>('LaborRole'),
    fetchPage: (page: number, size: number, query: string, signal) =>
      listLaborRoles(page, size, query || '', undefined, signal),
    mapToSelectorItem: mapRole,
    pageSize,
    search,
    // El modo lectura sólo bloquea interacción; una caché fría igualmente debe
    // consultar el catálogo para no representar carga pendiente como lista vacía.
    enabled: paginationMode === 'infinite',
    staleTime: SELECTOR_REFRESH_OPTIONS.staleTime,
    gcTime: 300_000,
  });

  const paginatedItems = useMemo(
    () => (paginatedQuery.data?.items ?? []).map(mapRole),
    [mapRole, paginatedQuery.data?.items],
  );
  const items = paginationMode === 'infinite' ? appendQuery.items : paginatedItems;
  const isLoading = paginationMode === 'infinite' ? appendQuery.isLoading : paginatedQuery.isLoading;
  const pagination = paginationMode === 'paginated'
    ? {
        page,
        pageSize,
        totalResults: paginatedQuery.data?.total ?? 0,
        onPageChange: setPage,
      }
    : undefined;

  return (
    <ListSelector
      label={label}
      required={required}
      disabled={disabled}
      readOnly={readOnly}
      items={items}
      selectedItems={selectedItems}
      selectedIds={selectedIds}
      onSelectionChange={onSelectionChange}
      maxHeight={maxHeight}
      minHeight={minHeight}
      maxSelections={maxSelections}
      searchPlaceholder="Buscar rol laboral..."
      search={search}
      onSearchChange={(value) => {
        setSearch(value);
        setPage(1);
      }}
      emptyIcon={<ShieldCheck className="w-6 h-6 text-placeholder-color opacity-50" />}
      emptyCreateAction="laborRole"
      pagination={pagination}
      hasNextPage={paginationMode === 'infinite' ? appendQuery.hasNextPage : false}
      isFetchingNextPage={paginationMode === 'infinite' && appendQuery.isFetchingNextPage}
      fetchNextPage={paginationMode === 'infinite' ? appendQuery.fetchNextPage : undefined}
      isLoading={isLoading}
    />
  );
}

export function LaborRoleListSelector({
  selectedIds,
  selectedItems,
  onSelectionChange,
  withModal = false,
  maxHeight,
  minHeight,
  label = 'Roles Laborales',
  title,
  subtitle,
  trigger,
  open: controlledOpen,
  onOpenChange: onControlledOpenChange,
  pageSize = 20,
  paginationMode = 'infinite',
  disabled = false,
  readOnly = false,
  required = false,
  maxSelections,
  disabledIds,
  disabledReason,
  workerPendingIds,
}: LaborRoleListSelectorProps) {
  const effectiveTitle = title || label;
  const isControlled = controlledOpen !== undefined;
  const [internalModalOpen, setInternalModalOpen] = useState(false);
  const effectiveModalOpen = isControlled ? controlledOpen : internalModalOpen;
  const [modalDraftIds, setModalDraftIds] = useState<string[]>(selectedIds);

  useEffect(() => {
    if (effectiveModalOpen) {
      setModalDraftIds(selectedIds);
    }
  }, [effectiveModalOpen, selectedIds]);

  const lookupQuery = useQuery({
    ...SELECTOR_REFRESH_OPTIONS,
    meta: governedOperationPagedQueryMeta<LaborRoleListItem, PagedResult<LaborRoleListItem>>('LaborRole'),
    queryKey: ['labor-roles', 'lookup-selector'],
    queryFn: ({ signal }) => listLaborRoles(1, 50, '', undefined, signal),
    enabled: withModal,
    staleTime: SELECTOR_REFRESH_OPTIONS.staleTime,
  });

  const resolvedSelectedItems = useMemo(() => {
    const map = new Map<string, ListSelectorItem>();
    if (selectedItems) {
      selectedItems.forEach((it) => map.set(String(it.id), it));
    }
    if (lookupQuery.data?.items) {
      lookupQuery.data.items.forEach((role) => {
        const item = laborRoleToItem(role);
        map.set(item.id, item);
      });
    }
    return selectedIds.map((id) => {
      const item = map.get(String(id)) ?? { id: String(id), name: `Rol #${id}`, category: 'Rol Laboral' };
      return applyLaborRoleAvailability(
        ensureLaborRoleNavigation(item),
        workerPendingIds,
        disabledIds,
        disabledReason,
      );
    });
  }, [selectedIds, selectedItems, lookupQuery.data?.items, disabledIds, disabledReason, workerPendingIds]);

  const resolvedDraftSelectedItems = useMemo(() => {
    const map = new Map<string, ListSelectorItem>();
    if (selectedItems) {
      selectedItems.forEach((it) => map.set(String(it.id), it));
    }
    if (lookupQuery.data?.items) {
      lookupQuery.data.items.forEach((role) => {
        const item = laborRoleToItem(role);
        map.set(item.id, item);
      });
    }
    return modalDraftIds.map((id) => {
      const item = map.get(String(id)) ?? { id: String(id), name: `Rol #${id}`, category: 'Rol Laboral' };
      return applyLaborRoleAvailability(
        ensureLaborRoleNavigation(item),
        workerPendingIds,
        disabledIds,
        disabledReason,
      );
    });
  }, [modalDraftIds, selectedItems, lookupQuery.data?.items, disabledIds, disabledReason, workerPendingIds]);

  const handleOpenChange = (open: boolean) => {
    if (open) setModalDraftIds(selectedIds);
    if (isControlled) {
      onControlledOpenChange?.(open);
    } else {
      setInternalModalOpen(open);
    }
  };

  const handleConfirm = () => {
    onSelectionChange(modalDraftIds);
    if (isControlled) {
      onControlledOpenChange?.(false);
    } else {
      setInternalModalOpen(false);
    }
  };

  if (withModal) {
    const isSingle = maxSelections === 1;
    const emptyText = isSingle
      ? 'Sin rol asignado — haz clic para asignar'
      : 'Sin roles asignados — haz clic para agregar';
    const actionLabel = isSingle
      ? (selectedIds.length > 0 ? 'Cambiar' : 'Asignar')
      : 'Gestionar';

    const renderedTrigger = trigger !== undefined
      ? trigger
      : (
        <SelectorTriggerCard
          title={effectiveTitle}
          required={required}
          icon={<ShieldCheck className="w-4 h-4" />}
          selectedItems={resolvedSelectedItems}
          emptyText={emptyText}
          actionLabel={readOnly ? 'Ver' : actionLabel}
          disabled={disabled}
        />
      );

    return (
      <PopoverModal
        isOpen={effectiveModalOpen}
        onOpenChange={handleOpenChange}
        onConfirm={readOnly ? undefined : handleConfirm}
        disabled={disabled}
        maxWidthClass="max-w-xl md:w-[580px]"
        trigger={renderedTrigger}
        title={subtitle ? effectiveTitle : (isSingle ? 'Asignar Rol Laboral' : 'Asignar Roles Laborales')}
        subtitle={subtitle ?? (isSingle ? 'Selecciona el rol laboral correspondiente' : 'Selecciona los roles laborales asociados')}
        confirmLabel="Guardar Cambios"
        cancelLabel={readOnly ? 'Cerrar' : 'Cancelar'}
      >
        {effectiveModalOpen && (
          <LaborRoleListBody
            selectedIds={modalDraftIds}
            selectedItems={resolvedDraftSelectedItems}
            onSelectionChange={setModalDraftIds}
            pageSize={pageSize}
            paginationMode={paginationMode}
            disabled={disabled}
            readOnly={readOnly}
            maxHeight={maxHeight}
            minHeight={minHeight}
            maxSelections={maxSelections}
            disabledIds={disabledIds}
            disabledReason={disabledReason}
            workerPendingIds={workerPendingIds}
          />
        )}
      </PopoverModal>
    );
  }

  return (
    <LaborRoleListBody
      label={effectiveTitle}
      required={required}
      disabled={disabled}
      readOnly={readOnly}
      selectedIds={selectedIds}
      selectedItems={resolvedSelectedItems}
      onSelectionChange={onSelectionChange}
      maxHeight={maxHeight}
      minHeight={minHeight}
      pageSize={pageSize}
      paginationMode={paginationMode}
      maxSelections={maxSelections}
      disabledIds={disabledIds}
      disabledReason={disabledReason}
      workerPendingIds={workerPendingIds}
    />
  );
}

export default LaborRoleListSelector;
