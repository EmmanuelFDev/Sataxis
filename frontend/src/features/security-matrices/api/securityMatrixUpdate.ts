import { api } from '@/services/api';
import { buildPartialUpdate } from '@/shared/api/partialUpdate';

const fields = ['code', 'name', 'description', 'matrixType', 'technicalPlatformId',
  'businessApplicationId', 'organizationUnitId', 'ownerPersonId', 'effectiveFrom', 'effectiveTo', 'notes'] as const;
type Matrix = Record<string, unknown> & { id: string };

export function securityMatrixEditable(value: Record<string, unknown>) {
  return Object.fromEntries(fields.map(field => [field, value[field]]));
}

export async function updateSecurityMatrix<T extends Matrix>(original: T, values: Record<string, unknown>): Promise<T> {
  const before = securityMatrixEditable(original);
  const after = securityMatrixEditable({ ...before, ...values });
  const patch = buildPartialUpdate(before, after, typeof original.rowVersion === 'string' ? original.rowVersion : undefined);
  if (!patch) return original;
  return api.raw<T>(`/api/securitymatrices/${original.id}`, { method: 'PATCH', body: JSON.stringify(patch) });
}
