import { useEffect, useState } from 'react';
import { Button } from '@/components/ui/button';
import type { PersonAgileRoleAssignmentItem } from '@/features/persons/agile/domain/personAgileAssignment.types';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { combineOperationReasonPolicies } from '@/shared/governed-operations/confirmOperationReason';
import { OperationReasonField } from '@/shared/governed-operations/OperationReasonField';
import { ActionModalLayout } from '@/shared/ui/Modal';
import { InlineCallout } from '@/shared/ui/InlineCallout';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';

export function AgilePersonAssignmentRemoveModal({
  assignment,
  isSubmitting,
  requiresApproval,
  requiredApprovalCount,
  onClose,
  onConfirm,
}: {
  assignment: PersonAgileRoleAssignmentItem | null;
  isSubmitting: boolean;
  requiresApproval: boolean;
  requiredApprovalCount: number;
  onClose: () => void;
  onConfirm: (reason: string) => Promise<boolean>;
}) {
  const [reason, setReason] = useState('');
  const [error, setError] = useState<string | null>(null);
  const executionPolicy = useActionExecutionPolicy({
    entityType: 'Person',
    operationType: `RemoveAgileAssignmentIn${assignment?.structureType ?? 'Tribe'}`,
  });
  const reasonPolicy = combineOperationReasonPolicies([executionPolicy]);
  const guard = useUnsavedChangesGuard(Boolean(assignment && reason), Boolean(assignment) && isSubmitting,
    { registerBeforeClose: false, blockStateChanges: true });
  const close = () => { void guard.discardThen(onClose); };

  useEffect(() => {
    setReason('');
    setError(null);
  }, [assignment?.id]);

  if (!assignment) return null;

  const handleConfirm = async () => {
    const normalizedReason = reason.trim();
    if (!reasonPolicy) {
      setError('No se pudo consultar la política de Motivo. Intentá nuevamente.');
      return;
    }
    if (reasonPolicy.mode === 'Required' && !normalizedReason) {
      setError('Debe indicar un motivo para retirar la asignación.');
      return;
    }
    setError(null);
    if (await onConfirm(reasonPolicy.mode === 'Hidden' ? '' : normalizedReason)) onClose();
  };

  return (
    <ActionModalLayout
      open
      onClose={close}
      title="Retirar asignación Agile"
      subtitle={`${assignment.personName} · ${assignment.agileRoleName}`}
      maxWidth="w-full max-w-lg"
      isSubmitting={isSubmitting}
      footer={(
        <>
          <Button type="button" variant="ghost" size="sm" onClick={close} disabled={isSubmitting}>
            Cancelar
          </Button>
          <Button
            type="button"
            variant="destructive"
            size="sm"
            disabled={!reasonPolicy || (reasonPolicy.mode === 'Required' && !reason.trim()) || isSubmitting}
            onClick={() => { void handleConfirm(); }}
          >
            Retirar
          </Button>
        </>
      )}
    >
      <div className="space-y-4 py-1">
        {error && (
          <InlineCallout tone="danger" size="sm">
            {error}
          </InlineCallout>
        )}
        <p className="rounded-lg border border-soft bg-muted/30 p-2.5 text-xs leading-relaxed text-secondary-color">
          {requiresApproval
            ? `El retiro requiere ${requiredApprovalCount} aprobación(es). La asignación y sus accesos seguirán efectivos hasta que el Worker complete la tarea.`
            : 'La asignación y sus accesos seguirán efectivos hasta que el Worker complete la tarea.'}
        </p>
        {reasonPolicy && <OperationReasonField id="agile-assignment-removal-reason"
          mode={reasonPolicy.mode} requiredByApproval={reasonPolicy.requiredByApproval}
          value={reason} onChange={setReason} disabled={isSubmitting} error={error ?? undefined} />}

      </div>
    </ActionModalLayout>
  );
}
