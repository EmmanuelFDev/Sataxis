import { LaborRoleDualListSelector } from '@/features/organization-unit-positions/components/LaborRoleDualListSelector';
import type { ListSelectorItem } from '@/shared/ui/ItemListSelector';
import { AssignmentSectionLayout } from '@/shared/ui/AssignmentSectionLayout';
import { useMemo, type ComponentProps } from 'react';
import type { PositionLaborRoleLookupItem } from '../domain/types/positionTypes';

export interface PositionLaborRolesTabProps {
  selectedRoleIds: string[];
  onChange: (roleIds: string[]) => void;
  disabled?: boolean;
  transferPermissions?: ComponentProps<typeof LaborRoleDualListSelector>['transferPermissions'];
  onPendingWarning?: (message: string) => void;
  pendingRoles?: PositionLaborRoleLookupItem[];
}

export function PositionLaborRolesTab({
  selectedRoleIds,
  onChange,
  disabled = false,
  transferPermissions,
  onPendingWarning,
  pendingRoles = [],
}: PositionLaborRolesTabProps) {
  const pendingIds = useMemo(
    () =>
      pendingRoles
        .filter((item) => item.deletionPending)
        .map((item) => String(item.id)),
    [pendingRoles],
  );

  const selectedItems = useMemo<ListSelectorItem[]>(() => {
    return pendingRoles.map((role) => ({
      id: String(role.id),
      name: role.name || String(role.id),
      secondaryText: role.code || 'Rol laboral',
      category: 'Rol Laboral',
      disabled: Boolean(role.deletionPending),
      disabledReason: role.deletionPending ? 'Desasignación pendiente' : undefined,
    }));
  }, [pendingRoles]);

  function handleRolesChange(newIds: string[]) {
    const merged = [...newIds];

    let attemptedPendingRemoval = false;
    for (const pendingId of pendingIds) {
      if (!merged.includes(pendingId)) {
        merged.push(pendingId);
        attemptedPendingRemoval = true;
      }
    }

    if (attemptedPendingRemoval) {
      onPendingWarning?.(
        'La asignación del Rol Laboral continúa vigente hasta que el Worker procese la desasignación.',
      );
    }

    onChange(merged);
  }

  return (
    <AssignmentSectionLayout
      title="Roles laborales"
      subtitle="Configura los roles laborales complementarios asociados a esta posición."
      className="h-full min-h-0 flex-1 overflow-hidden"
    >
      <LaborRoleDualListSelector
        label=""
        className="h-full min-h-0 flex-1"
        disabled={disabled}
        readOnly={disabled}
        transferPermissions={transferPermissions}
        selectedIds={selectedRoleIds}
        selectedItems={selectedItems}
        workerPendingIds={pendingIds}
        onSelectionChange={handleRolesChange}
        pageSize={20}
        minHeight={0}
        maxHeight="auto"
      />
    </AssignmentSectionLayout>
  );
}
