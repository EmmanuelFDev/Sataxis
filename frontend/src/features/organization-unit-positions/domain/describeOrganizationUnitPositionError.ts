import { ApiError } from '@/services/api';

export const EFFECTIVE_ASSIGNMENTS_ERROR = 'organization-unit-position-has-effective-assignments';

export interface DescribedPositionError {
  code?: string;
  message: string;
  count?: number;
  ids?: string[];
  retryable: boolean;
}

export function describeOrganizationUnitPositionError(error: unknown): DescribedPositionError {
  const payload = error instanceof ApiError
    ? error.payload
    : typeof error === 'object' && error !== null && 'payload' in error
      ? (error as { payload?: any }).payload
      : null;

  const rawMessage = error instanceof Error ? error.message : String(error);

  const code = typeof payload?.code === 'string'
    ? payload.code
    : rawMessage.includes(EFFECTIVE_ASSIGNMENTS_ERROR)
      ? EFFECTIVE_ASSIGNMENTS_ERROR
      : error instanceof ApiError
        ? String(error.status)
        : 'unknown-error';

  const count = typeof payload?.count === 'number'
    ? payload.count
    : undefined;

  const ids = Array.isArray(payload?.ids)
    ? payload.ids.filter((id: unknown): id is string => typeof id === 'string')
    : undefined;

  if (code === EFFECTIVE_ASSIGNMENTS_ERROR) {
    const assignmentCount = count ?? 1;
    return {
      code,
      count,
      ids,
      retryable: false,
      message: assignmentCount === 1
        ? 'No se puede desasignar la posición porque tiene 1 asignación de identidad vigente o futura.'
        : `No se puede desasignar la posición porque tiene ${assignmentCount} asignaciones de identidades vigentes o futuras.`,
    };
  }

  return {
    code,
    count,
    ids,
    retryable: true,
    message: error instanceof Error ? error.message : 'No se pudo completar el cambio de posición.',
  };
}
