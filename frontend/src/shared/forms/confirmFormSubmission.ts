import { sataxisConfirm } from '@/features/dialogs/SataxisDialogs';

export type FormSubmissionMode = 'create' | 'edit';

export interface FormSubmissionConfirmation {
  skipConfirmation?: boolean;
  title?: string;
  message?: string;
  confirmLabel?: string;
  cancelLabel?: string;
}

/** Confirmación reutilizable para el paso final de altas y modificaciones. */
export function confirmFormSubmission(
  mode: FormSubmissionMode,
  confirmation: FormSubmissionConfirmation = {},
): Promise<boolean> {
  if (confirmation.skipConfirmation) return Promise.resolve(true);
  const isCreate = mode === 'create';

  return sataxisConfirm(
    confirmation.message ?? (
      isCreate
        ? '¿Quiere crear este registro con la información ingresada?'
        : '¿Quiere guardar los cambios realizados?'
    ),
    {
      title: confirmation.title ?? (isCreate ? 'Confirmar alta' : 'Confirmar cambios'),
      confirmLabel: confirmation.confirmLabel ?? (isCreate ? 'Crear' : 'Guardar'),
      cancelLabel: confirmation.cancelLabel ?? 'Volver',
      tone: 'primary',
    },
  );
}
