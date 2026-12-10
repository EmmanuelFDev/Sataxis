import { useCallback, useRef } from 'react';
import { flushSync } from 'react-dom';
import type { z } from 'zod';
import type { FormSubmissionConfirmation, FormSubmissionMode } from '@/shared/forms/confirmFormSubmission';
import type { UseEditableFormReturn } from '@/shared/hooks/useEditableForm';
import { confirmOperationReason, type OperationReasonPolicy } from '@/shared/governed-operations/confirmOperationReason';
import type { AgileReasonedFormValues } from '../domain/agileCommon.types';

export function useAgileReasonedSave<TForm extends AgileReasonedFormValues>({
  form,
  schema,
  mode,
  entityLabel,
  policyFor,
  onSaved,
}: {
  form: UseEditableFormReturn<TForm>;
  schema: z.ZodType<TForm>;
  mode: FormSubmissionMode;
  entityLabel: string;
  policyFor: (values: TForm) => OperationReasonPolicy | null;
  onSaved?: () => void;
}) {
  const promptPending = useRef(false);
  const { formData, setFormData, handleSave, isDirty, isSaving } = form;

  return useCallback(async (
    confirmation?: FormSubmissionConfirmation,
    dataOverride?: TForm,
  ): Promise<boolean> => {
    const values = dataOverride ?? formData;
    if (promptPending.current || isSaving) return false;

    if (mode === 'edit' && !isDirty) {
      return handleSave(confirmation, values);
    }

    if (!schema.safeParse(values).success) {
      return handleSave({ ...confirmation, skipConfirmation: true }, values);
    }

    const policy = policyFor(values);
    if (!policy) return false;

    promptPending.current = true;
    try {
      const reason = await confirmOperationReason(mode, policy, values.reason,
        value => setFormData(previous => ({ ...previous, reason: value })), {
          ...confirmation,
          title: mode === 'create' ? `Confirmar alta de ${entityLabel}` : `Confirmar cambios de ${entityLabel}`,
        });
      if (reason === null) return false;

      const submitted = { ...values, reason: reason.trim() };
      // El guard de cierre debe ver el motivo incluso si la respuesta llega antes del siguiente render.
      flushSync(() => setFormData(submitted));
      const saved = await handleSave(
        { ...confirmation, skipConfirmation: true },
        submitted,
      );
      if (saved) onSaved?.();
      return saved;
    } finally {
      promptPending.current = false;
    }
  }, [entityLabel, formData, setFormData, handleSave, isDirty, isSaving, mode, schema, policyFor, onSaved]);
}
