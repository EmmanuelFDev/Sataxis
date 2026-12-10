import { useRef, useState } from 'react';
import { Button } from '@/components/ui/button';
import type { EntityId } from '@/shared/entityId';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { ActionModalLayout } from '@/shared/ui/Modal/ActionModalLayout';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { approvalPreviewConfirmation } from '@/shared/governed-operations/approvalPreview';
import { accessRemediationTasksApi } from '@/features/access-change-tasks/api/accessRemediationTasksApi';
import type { AccessDeviation } from '../domain/accessDeviationTypes';
import { createDeviationRemediationRequest, useAccessDeviationRemediation } from '../hooks/useAccessDeviationRemediation';

export function AccessDeviationRemediationModal({ deviation, onClose, onCreated }: {
  deviation: AccessDeviation;
  onClose: () => void;
  onCreated: (id: EntityId | null) => void;
}) {
  // Conservar el origen elegido aunque un refresco cambie el detalle del hallazgo.
  const [origin] = useState(deviation);
  const [reason, setReason] = useState('');
  const [isSubmitting, setSubmitting] = useState(false);
  const [error, setError] = useState('');
  const grant = origin.deviationType === 'MissingRequiredAccess';
  const label = grant ? 'Asignar' : 'Revocar';
  const mutation = useAccessDeviationRemediation(origin);
  const submitting = useRef(false);
  const guard = useUnsavedChangesGuard(reason !== '', isSubmitting, {
    registerBeforeClose: false,
    blockStateChanges: true,
    blockSearchChanges: true,
    preventExitWhileSaving: true,
  });
  const close = () => { void guard.discardThen(onClose); };
  const submit = async () => {
    if (submitting.current) return;
    submitting.current = true;
    setSubmitting(true);
    setError('');
    try {
      const policy = await accessRemediationTasksApi.previewCreationReason(createDeviationRemediationRequest(origin));
      const message = `¿Querés ${grant ? 'asignar' : 'revocar'} el acceso de este hallazgo?`;
      const preview = policy.approvalPreview ? approvalPreviewConfirmation(policy.approvalPreview, message) : undefined;
      const confirmed = await confirmOperationReason('edit', policy, reason, setReason, {
        message: preview?.message ?? message,
        confirmLabel: label, cancelLabel: 'Volver',
      });
      if (confirmed === null) return;
      const { id } = await mutation.mutateAsync(confirmed);
      guard.markSaved();
      onCreated(id);
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : 'No se pudo solicitar la remediación.');
    } finally {
      submitting.current = false;
      setSubmitting(false);
    }
  };
  return <ActionModalLayout open title={`${label} acceso`} onClose={close} isSubmitting={isSubmitting}
    footer={<>
      <Button type="button" variant="ghost" onClick={close} disabled={isSubmitting}>Cancelar</Button>
      <Button type="button" onClick={() => void submit()} disabled={isSubmitting}>{label}</Button>
    </>}>
    <p className="text-sm text-primary-color">{origin.roleLabel || origin.permissionLabel} ({origin.accountLabel})</p>
    <p className="text-xs text-secondary-color">
      {grant ? 'Se asignará el acceso requerido si conserva una autorización vigente.' : 'Se revocará el acceso no esperado identificado por este hallazgo.'}
      {' '}La operación queda sujeta a las aprobaciones y verificaciones vigentes.
    </p>
    {error && <p role="alert" className="text-sm text-destructive">{error}</p>}
  </ActionModalLayout>;
}
