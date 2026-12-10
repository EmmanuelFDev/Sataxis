import type { AppDraft } from './businessApplicationTypes';

export type ApplicationValidationErrors = Partial<Record<'code' | 'name', string>>;

export function validateApplicationDraft(draft: AppDraft | null): ApplicationValidationErrors {
  if (!draft) return {};
  const errors: ApplicationValidationErrors = {};
  if (!draft.code.trim()) errors.code = 'El código es obligatorio.';
  if (!draft.name.trim()) errors.name = 'El nombre es obligatorio.';
  else if (draft.name.trim().length > 180) errors.name = 'El nombre admite hasta 180 caracteres.';
  return errors;
}
