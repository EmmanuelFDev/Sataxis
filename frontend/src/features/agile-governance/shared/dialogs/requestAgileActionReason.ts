import { sataxisConfirm, sataxisPrompt } from '@/features/dialogs/SataxisDialogs';
import type { OperationReasonPolicy } from '@/shared/governed-operations/confirmOperationReason';

const AGILE_CHANGE_REASON_MAX_LENGTH = 4000;

export function requestAgileActionReason(
  message: string,
  title: string,
  confirmLabel: string,
  policy: OperationReasonPolicy,
  tone: 'primary' | 'danger' = 'primary',
): Promise<string | null> {
  if (policy.mode === 'Hidden') {
    return sataxisConfirm(message, { title, confirmLabel, cancelLabel: 'Volver', tone })
      .then(confirmed => confirmed ? '' : null);
  }
  return sataxisPrompt(message, '', {
    title,
    confirmLabel,
    cancelLabel: 'Volver',
    inputLabel: 'Motivo',
    inputOptional: policy.mode === 'Optional',
    placeholder: 'Explique el motivo de la operación...',
    required: policy.mode === 'Required',
    requiredMessage: policy.mode === 'Required' ? 'El motivo de la operación es obligatorio.' : undefined,
    inputHint: policy.requiredByApproval ? 'La aprobación requiere un motivo.' : undefined,
    maxLength: AGILE_CHANGE_REASON_MAX_LENGTH,
    tone,
  });
}
