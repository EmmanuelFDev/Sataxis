import { sataxisPrompt } from '@/features/dialogs/SataxisDialogs';
import { confirmFormSubmission, type FormSubmissionConfirmation, type FormSubmissionMode } from '@/shared/forms/confirmFormSubmission';
import type { OperationReasonMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';
import type { ActionExecutionPolicyResolution } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import type { FormSubmissionConfirmationHandler } from '@/shared/hooks/useEditableForm';

export interface OperationReasonPolicy {
  mode: OperationReasonMode;
  requiredByApproval: boolean;
}

function canonicalConfirmationTitle(title: string): string {
  return title.replace(/^Confirmar:\s*/i, '').trim();
}

function comparableConfirmationText(value: string): string {
  return value.trim().replace(/^[¿¡]|[?!.]$/g, '').trim().toLocaleLowerCase('es');
}

export function combineOperationReasonPolicies(policies: ActionExecutionPolicyResolution[]): OperationReasonPolicy | null {
  if (policies.some(policy => !policy.isReady || !policy.operationReasonMode)) return null;
  return {
    mode: policies.some(policy => policy.operationReasonMode === 'Required') ? 'Required'
      : policies.some(policy => policy.operationReasonMode === 'Optional') ? 'Optional' : 'Hidden',
    requiredByApproval: policies.some(policy => policy.operationReasonRequiredByApproval === true),
  };
}

/** Confirma una sola vez y conserva el texto ingresado si se vuelve al borrador. */
export async function confirmOperationReason(
  mode: FormSubmissionMode,
  policy: OperationReasonPolicy,
  value: string,
  onChange: (value: string) => void,
  confirmation: FormSubmissionConfirmation = {},
): Promise<string | null> {
  const isCreate = mode === 'create';
  if (policy.mode === 'Hidden') {
    return await confirmFormSubmission(mode, { ...confirmation, skipConfirmation: false }) ? value.trim() : null;
  }
  const title = canonicalConfirmationTitle(confirmation.title ?? (isCreate ? 'Confirmar alta' : 'Confirmar cambios'));
  const requestedMessage = confirmation.message ?? (isCreate
      ? '¿Quiere crear este registro con la información ingresada?'
      : '¿Quiere guardar los cambios realizados?');
  const message = comparableConfirmationText(requestedMessage) === comparableConfirmationText(title)
    ? ''
    : requestedMessage;
  const confirmedReason = await sataxisPrompt(
    message,
    value,
    {
      title,
      confirmLabel: confirmation.confirmLabel ?? (isCreate ? 'Crear' : 'Guardar'),
      cancelLabel: confirmation.cancelLabel ?? 'Volver',
      inputLabel: 'Motivo',
      inputOptional: policy.mode === 'Optional',
      required: policy.mode === 'Required',
      requiredMessage: policy.mode === 'Required' ? 'Debe indicar un motivo.' : undefined,
      inputHint: policy.requiredByApproval ? 'La aprobación requiere un motivo.' : undefined,
      maxLength: 4000,
      onValueChange: onChange,
    },
  );
  if (confirmedReason !== null) onChange(confirmedReason);
  return confirmedReason;
}

export function operationReasonConfirmation<T>(
  resolvePolicy: (data: T) => OperationReasonPolicy | null,
  readReason: (data: T) => string,
  writeReason: (data: T, reason: string) => T,
  confirmationFor?: (data: T) => FormSubmissionConfirmation | undefined | Promise<FormSubmissionConfirmation | undefined>,
): FormSubmissionConfirmationHandler<T> {
  const confirm: FormSubmissionConfirmationHandler<T> = async (data: T, mode: FormSubmissionMode, confirmation: FormSubmissionConfirmation | undefined,
    updateDraft: (update: (previous: T) => T) => void): Promise<T | null> => {
    const policy = resolvePolicy(data);
    if (!policy) return null;
    const specificConfirmation = confirmationFor ? await confirmationFor(data) : undefined;
    const reason = await confirmOperationReason(mode, policy, readReason(data),
      value => updateDraft(previous => writeReason(previous, value)), { ...confirmation, ...specificConfirmation });
    return reason === null ? null : writeReason(data, reason);
  };
  confirm.validateConfirmedData = data => {
    const policy = resolvePolicy(data);
    if (!policy) return 'No se pudo verificar la regla de Motivo. Conserve el borrador y vuelva a confirmar cuando termine la consulta.';
    if (policy.mode === 'Required' && !readReason(data).trim())
      return 'La regla vigente requiere un Motivo. Vuelva a confirmar el cambio para ingresarlo.';
    return undefined;
  };
  return confirm;
}
