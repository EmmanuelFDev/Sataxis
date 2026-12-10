import { useRef, useState } from 'react';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import type {
  AccessDeviation,
  AccessDeviationResolutionAction,
} from '../domain/accessDeviationTypes';

const MANAGEABLE_STATUSES = new Set(['Open', 'InReview', 'PendingRemediation']);

export function canApplyAccessDeviationAction(deviation: AccessDeviation): boolean {
  return !deviation.isDeleted && MANAGEABLE_STATUSES.has(deviation.status);
}

interface AccessDeviationActionFormErrors {
  comment?: string;
}

export interface UseAccessDeviationActionFormOptions {
  deviation: AccessDeviation;
  action: AccessDeviationResolutionAction;
  disabled?: boolean;
  assignRecipient?: boolean;
  onSubmit: (
    deviation: AccessDeviation,
    action: AccessDeviationResolutionAction,
    comment: string,
  ) => Promise<void>;
  onSuccess?: () => void;
}

export function useAccessDeviationActionForm({
  deviation,
  action,
  disabled = false,
  assignRecipient = false,
  onSubmit,
  onSuccess,
}: UseAccessDeviationActionFormOptions) {
  const [origin] = useState(deviation);
  const [assigneeId, setAssigneeId] = useState(origin.assignedSysUserId ?? '');
  const [comment, setComment] = useState('');
  const [errors, setErrors] = useState<AccessDeviationActionFormErrors>({});
  const [isSubmitting, setSubmitting] = useState(false);
  const submitting = useRef(false);

  const handleCommentChange = (value: string) => {
    setComment(value);
    setErrors(current => ({ ...current, comment: undefined }));
  };

  const handleSubmit = async (event?: React.FormEvent) => {
    event?.preventDefault();
    if (disabled || submitting.current || !canApplyAccessDeviationAction(origin)) return;

    const confirmed = await confirmOperationReason('edit', { mode: 'Required', requiredByApproval: false },
      comment, handleCommentChange, {
        message: action === 'acceptrisk' ? '¿Querés aceptar el riesgo de este hallazgo?'
          : action === 'assign' ? '¿Querés enviar este hallazgo a revisión?'
          : '¿Querés marcar este hallazgo como falso positivo?',
        confirmLabel: 'Guardar', cancelLabel: 'Volver',
      });
    if (confirmed === null) return;

    const nextErrors: AccessDeviationActionFormErrors = {};
    if (!confirmed.trim()) nextErrors.comment = 'Debe ingresar el motivo de la resolución.';
    if (confirmed.length > 4000) nextErrors.comment = 'El motivo no puede superar los 4000 caracteres.';
    setErrors(nextErrors);
    if (Object.keys(nextErrors).length > 0) return;
    submitting.current = true; setSubmitting(true);

    try {
      await onSubmit(assignRecipient ? { ...origin, assignedSysUserId: assigneeId || null } : origin, action, confirmed.trim());
      onSuccess?.();
    } catch {
      // La mutación responsable presenta el error operativo mediante el toast global.
    } finally { submitting.current = false; setSubmitting(false); }
  };

  return {
    action,
    isSubmitting,
    isDirty: comment !== '' || (assignRecipient && assigneeId !== (origin.assignedSysUserId ?? '')),
    assigneeId,
    setAssigneeId,
    comment,
    errors,
    canApply: canApplyAccessDeviationAction(deviation),
    handleCommentChange,
    handleSubmit,
  };
}
