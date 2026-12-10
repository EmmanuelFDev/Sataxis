import { FormSubmissionError } from '@/shared/forms/FormSubmissionError';

export function mapCostCenterSubmissionError(
  error: unknown,
  selectedPersonIds: readonly string[],
): unknown {
  if (selectedPersonIds.length === 0) return error;

  const message = error instanceof Error ? error.message : String(error ?? '');
  const isPersonSelectionError = /\bpersonas?\b|pertenece a otra empresa|asignad[ao] al centro de costo|solicitud de eliminaci[oó]n pendiente/i.test(message);
  if (!isPersonSelectionError) return error;

  return new FormSubmissionError(message, {
    selectedPersonIds: message,
  });
}
