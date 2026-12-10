import { useCallback, useEffect, useMemo, useState, type ComponentProps } from 'react';
import {
  PositionListSelector,
  LaborRoleDualListSelector,
} from '@/features/organization-unit-positions';
import type { ListSelectorItem } from '@/shared/ui/ItemListSelector';
import { PopoverModal } from '@/shared/ui/ItemListSelector';
import { AssignmentSectionLayout } from '@/shared/ui/AssignmentSectionLayout';
import type { PersistedOrganizationUnitPosition } from '../domain/organizationUnitPositionsEditorTypes';
import { Loader } from '@/components/ui/Loaders/Loader';
import { Button } from '@/components/ui/button';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { Pill } from '@/shared/ui/Pill/Pill';
import { GovernedOperationStatusPill } from '@/shared/ui/GovernedOperationStatusPill';
import { GovernedOperationStatusCell } from '@/shared/ui/GovernedOperationStatusPill/GovernedOperationStatusCell';
import { hasPendingOrganizationUnitPositionOperation } from '../domain/organizationUnitPositionsEditorTypes';
import { entityNavigationTarget } from '@/shared/navigation/entityListNavigation';
import { ShieldCheck } from 'lucide-react';

export interface OrganizationUnitPositionsTabProps {
  selectedPositionIds: string[];
  additionalRoleIdsByPositionId: Record<string, string[]>;
  persistedRelationsByPositionId?: Record<string, PersistedOrganizationUnitPosition>;
  listMode?: 'flat' | 'dual';
  disabled?: boolean;
  readOnly?: boolean;
  positionTransfers?: ComponentProps<typeof PositionListSelector>['transferPermissions'];
  laborRoleTransfers?: (positionId: string) => ComponentProps<typeof LaborRoleDualListSelector>['transferPermissions'];
  canEditAdditionalRoles?: boolean;
  isLoading?: boolean;
  error?: unknown;
  operationErrorsByPositionId?: Record<string, string>;
  onRetry?: () => void;
  onSelectedPositionIdsChange: (ids: string[]) => void;
  onAdditionalRolesChange: (positionId: string, laborRoleIds: string[]) => void;
  onAddAdditionalRolesToPositions?: (positionIds: string[], roleIds: string[]) => void;
  initialDiscoveredPositions?: ListSelectorItem[];
  onPositionDiscovered?: (item: ListSelectorItem) => void;
}

type ModalTarget = 'single' | 'bulk';

function governedOperationsOf(relation: PersistedOrganizationUnitPosition | undefined) {
  const operations = [
    ...(relation?.governedOperations ?? []),
    ...(relation?.laborRoles?.flatMap(role => role.governedOperations ?? []) ?? []),
  ];
  return operations.filter((operation, index) =>
    operations.findIndex(candidate => candidate.taskId === operation.taskId) === index);
}

function pendingReason(relation: PersistedOrganizationUnitPosition | undefined) {
  if (!hasPendingOrganizationUnitPositionOperation(relation)) return undefined;
  return relation?.deletionPending && !governedOperationsOf(relation).length
    ? 'Desasignación pendiente'
    : 'Cambio gobernado pendiente';
}

export function OrganizationUnitPositionsTab({
  selectedPositionIds,
  additionalRoleIdsByPositionId,
  persistedRelationsByPositionId = {},
  listMode = 'dual',
  disabled = false,
  readOnly = false,
  positionTransfers,
  laborRoleTransfers,
  canEditAdditionalRoles = !readOnly,
  isLoading = false,
  error,
  operationErrorsByPositionId = {},
  onRetry,
  onSelectedPositionIdsChange,
  onAdditionalRolesChange,
  onAddAdditionalRolesToPositions,
  initialDiscoveredPositions = [],
  onPositionDiscovered,
}: OrganizationUnitPositionsTabProps) {
  const [positionItemsById, setPositionItemsById] = useState<Record<string, ListSelectorItem>>({});
  const [activePositionId, setActivePositionId] = useState<string | null>(null);
  const [rolesModalOpen, setRolesModalOpen] = useState(false);
  const [modalTarget, setModalTarget] = useState<ModalTarget>('single');
  const [markedPositionIds, setMarkedPositionIds] = useState<string[]>([]);
  // Borrador local de roles dentro del modal (solo se confirma al presionar Aplicar)
  const [modalDraftRoleIds, setModalDraftRoleIds] = useState<string[]>([]);

  // Memorizar posiciones descubiertas
  useEffect(() => {
    if (initialDiscoveredPositions.length > 0) {
      setPositionItemsById((prev) => {
        let changed = false;
        const next = { ...prev };
        for (const item of initialDiscoveredPositions) {
          if (!next[item.id]) {
            next[item.id] = item;
            changed = true;
          }
        }
        return changed ? next : prev;
      });
    }
  }, [initialDiscoveredPositions]);

  const handlePositionDiscovered = useCallback((item: ListSelectorItem) => {
    onPositionDiscovered?.(item);
    setPositionItemsById((prev) => {
      if (prev[item.id]?.name === item.name && prev[item.id]?.secondaryText === item.secondaryText) {
        return prev;
      }
      return { ...prev, [item.id]: item };
    });
  }, [onPositionDiscovered]);

  const resolvedSelectedItems = useMemo(() => {
    return selectedPositionIds.map((id) => {
      const cached = positionItemsById[id];
      const name = cached?.name ?? `Posición`;
      const code = cached?.secondaryText || 'Posición laboral';
      const relation = persistedRelationsByPositionId[id];
      const blockedReason = pendingReason(relation);
      const operationError = operationErrorsByPositionId[id];
      const secondaryText = blockedReason
        ? `${code} · ${blockedReason}`
        : code;
      const governedOperations = governedOperationsOf(relation);
      const governedStatus = governedOperations.length ? (
        <GovernedOperationStatusCell operations={governedOperations} />
      ) : undefined;
      const rejectionStatus = !governedStatus && operationError ? (
        <Pill
          variant="rose"
          type="muted"
          size="xs"
          title={operationError}
        >
          Desasignación rechazada
        </Pill>
      ) : undefined;
      return {
        id,
        name,
        secondaryText,
        category: cached?.category ?? 'Posición',
        disabled: Boolean(blockedReason),
        disabledReason: blockedReason,
        statusIndicator: governedStatus ?? rejectionStatus,
        compactStatusIndicator: governedStatus ?? rejectionStatus,
        navigationTargets: cached?.navigationTargets ?? [entityNavigationTarget('position', id)],
      };
    });
  }, [operationErrorsByPositionId, selectedPositionIds, positionItemsById, persistedRelationsByPositionId]);

  const activePositionItem = activePositionId ? positionItemsById[activePositionId] : null;
  const activeRelation = activePositionId
    ? persistedRelationsByPositionId[activePositionId]
    : undefined;
  const activeRelationPending = hasPendingOrganizationUnitPositionOperation(activeRelation);
  const activeRoleOperations = activeRelation?.laborRoles
    ?.flatMap(role => role.governedOperations ?? []) ?? [];
  const activePendingRoleIds = activePositionId
    ? persistedRelationsByPositionId[activePositionId]?.pendingLaborRoleIds ?? []
    : [];
  const activeSelectedRoleItems = useMemo<ListSelectorItem[]>(
    () => (activeRelation?.laborRoles ?? []).map((role) => ({
      id: role.laborRoleId,
      name: role.name,
      secondaryText: role.code || 'Rol laboral',
      category: 'Rol Laboral',
      navigationTargets: [entityNavigationTarget('laborRole', role.laborRoleId)],
    })),
    [activeRelation?.laborRoles],
  );

  // Posiciones marcadas elegibles para operación masiva (excluir desasignación pendiente)
  const eligibleBulkPositionIds = useMemo(
    () => markedPositionIds.filter(
      (id) => !hasPendingOrganizationUnitPositionOperation(persistedRelationsByPositionId[id]),
    ),
    [markedPositionIds, persistedRelationsByPositionId],
  );

  const openSingleRolesModal = useCallback((positionId: string, currentRoles: string[]) => {
    setActivePositionId(positionId);
    setModalTarget('single');
    setModalDraftRoleIds(currentRoles);
    setRolesModalOpen(true);
  }, []);

  const openBulkRolesModal = useCallback(() => {
    setModalTarget('bulk');
    setModalDraftRoleIds([]);
    setRolesModalOpen(true);
  }, []);

  const handleConfirmRoles = useCallback(() => {
    if (modalTarget === 'single') {
      if (activePositionId) {
        onAdditionalRolesChange(
          activePositionId,
          Array.from(new Set([...modalDraftRoleIds, ...activePendingRoleIds])),
        );
      }
    } else {
      // Operación masiva: aditiva
      onAddAdditionalRolesToPositions?.(eligibleBulkPositionIds, modalDraftRoleIds);
      setMarkedPositionIds([]);
    }
    setRolesModalOpen(false);
  }, [
    modalTarget,
    activePositionId,
    modalDraftRoleIds,
    activePendingRoleIds,
    eligibleBulkPositionIds,
    onAdditionalRolesChange,
    onAddAdditionalRolesToPositions,
  ]);

  const handleModalOpenChange = useCallback((open: boolean) => {
    setRolesModalOpen(open);
  }, []);

  // Título del modal según el modo
  const modalTitle = useMemo(() => {
    if (modalTarget === 'bulk') {
      return `Asignar roles adicionales a ${eligibleBulkPositionIds.length} posición${eligibleBulkPositionIds.length !== 1 ? 'es' : ''}`;
    }
    return activePositionItem?.name
      ? `Roles adicionales — ${activePositionItem.name}`
      : 'Roles adicionales';
  }, [modalTarget, eligibleBulkPositionIds.length, activePositionItem?.name]);

  if (isLoading) {
    return (
      <div className="flex h-full min-h-0 flex-1 flex-col items-center justify-center w-full text-center text-xs text-placeholder-color rounded-2xl border border-soft bg-slate-50/50 shadow-inner">
        <Loader type="spinner" size={24} withWrapper={false} />
        <span className="mt-2.5">Cargando posiciones laborales...</span>
      </div>
    );
  }

  if (error) {
    return (
      <div className="flex flex-col items-center justify-center h-full gap-3 py-12 text-center">
        <span className="text-xs text-rose-600">
          No se pudieron cargar las posiciones y sus roles.
        </span>
        {onRetry ? (
          <Button type="button" variant="ghost" size="xs" onClick={onRetry}>
            Reintentar
          </Button>
        ) : null}
      </div>
    );
  }

  return (
    <div className="flex flex-col flex-1 min-h-0 h-full w-full pt-0 gap-0 overflow-hidden">
      <AssignmentSectionLayout
        title="Posiciones laborales"
        subtitle="Asigna y administra las posiciones laborales habilitadas en esta unidad organizativa."
        className="h-full min-h-0 flex-1 overflow-hidden"
      >
        {/* Barra de acción masiva: visible solo cuando hay posiciones elegibles marcadas */}
        <PositionListSelector
          title=""
          subtitle={undefined}
          listMode={listMode}
          paginationMode="infinite"
          selectedIds={selectedPositionIds}
          selectedItems={resolvedSelectedItems}
          onSelectionChange={onSelectedPositionIdsChange}
          disabled={disabled || readOnly}
          transferPermissions={positionTransfers}
          maxHeight="auto"
          minHeight={0}
          className="h-full min-h-0 flex-1"
          onPositionDiscovered={handlePositionDiscovered}
        onMarkedAddedIdsChange={setMarkedPositionIds}
        getItemSecondaryText={(item: ListSelectorItem) => {
          const baseText = item.secondaryText || 'Posición laboral';
          if (operationErrorsByPositionId[item.id]) return baseText;
          const blockedReason = pendingReason(persistedRelationsByPositionId[item.id]);
          return blockedReason
            ? `${baseText} · ${blockedReason}`
            : baseText;
        }}
        addedBulkActions={
          onAddAdditionalRolesToPositions && !disabled && !readOnly
            ? [
              {
                label: 'Asignar Roles',
                onClick: openBulkRolesModal,
                disabled: disabled || readOnly,
              },
            ]
            : undefined
        }
        renderSelectedItemMenuActions={(item: ListSelectorItem) => {
          const roles = additionalRoleIdsByPositionId[item.id] ?? [];
          const unassignmentPending = hasPendingOrganizationUnitPositionOperation(
            persistedRelationsByPositionId[item.id],
          );
          if (unassignmentPending || !canEditAdditionalRoles) return [];
          const count = roles.length;
          const buttonLabel =
            count === 0
              ? 'Roles adicionales'
              : count === 1
                ? '1 Rol adicional'
                : `${count} Roles adicionales`;

          return [
            <DropdownListItem
              key="additional-roles"
              icon={<ShieldCheck className="size-4" />}
              label={buttonLabel}
              isDisabled={disabled || readOnly || unassignmentPending}
              onClick={() => {
                openSingleRolesModal(item.id, roles);
              }}
            />,
          ];
        }}
        />
      </AssignmentSectionLayout>

      {/* Modal unificado de roles (individual y masivo) */}
      <PopoverModal
        isOpen={rolesModalOpen}
        onOpenChange={handleModalOpenChange}
        onConfirm={readOnly ? undefined : handleConfirmRoles}
        disabled={disabled || (modalTarget === 'single' && activeRelationPending)}
        compact
        maxWidthClass="max-w-4xl md:w-[860px]"
        bodyClassName="h-[320px] max-h-[calc(90dvh-9rem)] flex-none overflow-hidden"
        trigger={null}
        title={modalTitle}
        subtitle={
          modalTarget === 'bulk'
            ? 'Los roles seleccionados se agregarán a todas las posiciones marcadas sin reemplazar los roles existentes.'
            : 'Configura los roles laborales complementarios para esta posición dentro de la unidad.'
        }
        confirmLabel="Aplicar roles"
        cancelLabel={readOnly ? 'Cerrar' : 'Cancelar'}
      >
        {rolesModalOpen && (
          <div className="flex h-full min-h-0 flex-1 flex-col gap-2 overflow-hidden">
            {modalTarget === 'single' && activeRoleOperations.length > 0 && (
              <div className="flex flex-wrap gap-2">
                {activeRoleOperations.map(operation => (
                  <GovernedOperationStatusPill key={operation.taskId} operation={operation} />
                ))}
              </div>
            )}
            <LaborRoleDualListSelector
              selectedIds={modalDraftRoleIds}
              selectedItems={modalTarget === 'single' ? activeSelectedRoleItems : undefined}
              onSelectionChange={setModalDraftRoleIds}
              workerPendingIds={modalTarget === 'single' ? activePendingRoleIds : []}
              disabled={disabled || (modalTarget === 'single' && activeRelationPending)}
              readOnly={readOnly}
              transferPermissions={modalTarget === 'single' && activePositionId
                ? laborRoleTransfers?.(activePositionId)
                : undefined}
              minHeight={0}
              maxHeight="auto"
              className="h-full min-h-0 flex-1"
            />
          </div>
        )}
      </PopoverModal>
    </div>
  );
}

export default OrganizationUnitPositionsTab;
