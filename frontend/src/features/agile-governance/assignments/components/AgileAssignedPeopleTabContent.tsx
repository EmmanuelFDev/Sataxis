import { useState } from 'react';
import { notifyError, useToastNotification } from '@/shared/hooks/useToastNotification';
import type { PersonAgileRoleAssignmentItem } from '@/features/persons/agile/domain/personAgileAssignment.types';
import { personAgileAssignmentCreatedMessage } from '@/features/persons/domain/personAgileRoleAssignmentMessages';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { useGrantedResourcePermissions } from '@/features/auth/AuthContext';
import { hasActiveGovernedOperationWork } from '@/shared/governed-operations/governedOperationSchema';
import { useCreateAgilePersonAssignment } from '../hooks/useCreateAgilePersonAssignment';
import { useRemoveAgilePersonAssignment } from '../hooks/useRemoveAgilePersonAssignment';
import { AgileAssignedPeopleList, type AgileAssignedPeopleNavigation } from './AgileAssignedPeopleList';
import {
  AgilePersonAssignmentCreateModal,
  type AgilePersonAssignmentTarget,
} from './AgilePersonAssignmentCreateModal';
import { AgilePersonAssignmentRemoveModal } from './AgilePersonAssignmentRemoveModal';
import { AgilePersonAssignmentDetailsModal } from './AgilePersonAssignmentDetailsModal';
import { useNestedModalNavigation } from '@/shared/hooks/useNestedModalNavigation';
import { PersonAgilePlanModal } from '@/features/persons/agile/components/PersonAgilePlanModal';

export function AgileAssignedPeopleTabContent({
  target,
  items,
  navigation,
  isLoading,
  refreshing,
  error,
  search,
  onSearchChange,
  canManage,
  showStructure = false,
  emptyMessage,
}: {
  target: AgilePersonAssignmentTarget;
  items: PersonAgileRoleAssignmentItem[];
  navigation: AgileAssignedPeopleNavigation;
  isLoading: boolean;
  refreshing?: boolean;
  error?: string | null;
  search: string;
  onSearchChange: (value: string) => void;
  canManage: boolean;
  showStructure?: boolean;
  emptyMessage: string;
}) {
  const resourcePermissions = useGrantedResourcePermissions();
  const canAssign = canManage && (target.scope === 'structure'
    ? resourcePermissions?.includes(`Person.AssignAgileRoleIn${target.structure.structureType}`)
    : resourcePermissions?.some(key => key.startsWith('Person.AssignAgileRoleIn')));
  const targetId = target.scope === 'structure' ? target.structure.id : target.role.id;
  const details = useNestedModalNavigation<PersonAgileRoleAssignmentItem>(
    `agile-person-assignment:${target.scope}:${String(targetId)}`,
  );
  const [createOpen, setCreateOpen] = useState(false);
  const [removalTarget, setRemovalTarget] = useState<PersonAgileRoleAssignmentItem | null>(null);
  const [validityTarget, setValidityTarget] = useState<PersonAgileRoleAssignmentItem | null>(null);
  const createAssignment = useCreateAgilePersonAssignment();
  const removal = useRemoveAgilePersonAssignment();
  const { notifySuccess } = useToastNotification();
  const deletePolicy = useActionExecutionPolicy({
    entityType: 'Person',
    operationType: `RemoveAgileAssignmentIn${removalTarget?.structureType ?? 'Tribe'}`,
    enabled: removalTarget !== null,
  });
  const requiredApprovalCount = deletePolicy.requiredApprovalCount ?? 0;
  const requiresApproval = requiredApprovalCount > 0;
  const subtitle = target.scope === 'structure'
    ? `Asignaciones de Roles Agile en ${target.structure.name}, incluidas las programadas y finalizadas.`
    : `Asignaciones de ${target.role.name}, agrupadas por estructura.`;

  const handleRemove = async (assignment: PersonAgileRoleAssignmentItem) => {
    if ((assignment.governedOperations ?? []).some(hasActiveGovernedOperationWork)) {
      notifyError(
        'La asignación tiene una operación gobernada en curso. Espere su finalización antes de retirarla.',
        'Cambio en curso',
      );
      return;
    }
    setRemovalTarget(assignment);
  };

  const confirmRemoval = async (reason: string) => {
    if (!removalTarget) return false;
    try {
      await removal.remove(removalTarget, reason);
      notifySuccess(requiresApproval
        ? 'Se solicitó la aprobación para retirar la asignación. La asignación y sus accesos siguen efectivos.'
        : 'La solicitud de retiro fue enviada al Worker. La asignación y sus accesos siguen efectivos hasta que termine la tarea.');
      return true;
    } catch (error) {
      notifyError(
        error instanceof Error ? error.message : 'No se pudo retirar la asignación Agile.',
        'Error al retirar asignación',
      );
      return false;
    }
  };

  return (
    <>
      <AgileAssignedPeopleList
        items={items}
        navigation={navigation}
        isLoading={isLoading}
        refreshing={refreshing}
        error={error}
        isBusy={createAssignment.isPending || removal.isPending}
        search={search}
        onSearchChange={onSearchChange}
        showStructure={showStructure}
        emptyMessage={emptyMessage}
        title='Identidades asignadas'
        subtitle={subtitle}
        canAssign={Boolean(canAssign)}
        onAssign={canAssign ? () => setCreateOpen(true) : undefined}
        canManage={canManage}
        pendingAssignmentId={removal.pendingAssignmentId}
        onOpen={details.openView}
        onEditValidity={setValidityTarget}
        onRemove={assignment => { void handleRemove(assignment); }}
      />

      {details.selectedItem && (
        <AgilePersonAssignmentDetailsModal
          open={details.isViewing}
          item={details.selectedItem}
          onClose={details.close}
        />
      )}

      {createOpen && (
        <AgilePersonAssignmentCreateModal
          open
          target={target}
          isSubmitting={createAssignment.isPending}
          onClose={() => setCreateOpen(false)}
          onSubmit={async payload => {
            const created = await createAssignment.create(payload);
            notifySuccess(personAgileAssignmentCreatedMessage(created));
            return true;
          }}
        />
      )}

      <AgilePersonAssignmentRemoveModal
        assignment={removalTarget}
        isSubmitting={removal.isPending}
        requiresApproval={requiresApproval}
        requiredApprovalCount={requiredApprovalCount}
        onClose={() => setRemovalTarget(null)}
        onConfirm={confirmRemoval}
      />
      {validityTarget && <PersonAgilePlanModal assignment={validityTarget} action="editvalidity" onClose={() => setValidityTarget(null)} />}
    </>
  );
}
