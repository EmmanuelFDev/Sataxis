import type { Person } from '../../domain/types/personTypes';
import { resolvePersonVisibleName } from '../../domain/personName';

const EMPLOYMENT_STATUSES = [
  { value: 'Active', label: 'Activo', aliases: ['active', 'activo'] },
  { value: 'Inactive', label: 'Inactivo', aliases: ['inactive', 'inactivo'] },
  { value: 'Terminated', label: 'Baja', aliases: ['terminated', 'baja', 'closed', 'cerrado'] },
  { value: 'Leave', label: 'Licencia', aliases: ['leave', 'licencia'] },
  { value: 'Suspended', label: 'Suspendido', aliases: ['suspended', 'suspendido'] },
] as const;

export type PersonEmploymentStatus = (typeof EMPLOYMENT_STATUSES)[number]['value'];

export const PERSON_STATUS_OPTIONS = EMPLOYMENT_STATUSES.map(({ value, label }) => ({ value, label }));

function employmentStatusOption(status?: string | null) {
  const normalized = status?.trim().toLowerCase();
  return EMPLOYMENT_STATUSES.find(option => option.aliases.some(alias => alias === normalized));
}

export function canonicalPersonStatus(status?: string | null): PersonEmploymentStatus | undefined {
  return employmentStatusOption(status)?.value;
}

export function formatPersonStatus(status?: string | null): string {
  if (!status?.trim()) return 'Sin estado';
  return employmentStatusOption(status)?.label ?? 'Estado desconocido';
}

export function formatPersonFullName(
  person?: (Partial<Pick<Person, 'visibleName' | 'fullName' | 'firstName' | 'lastName'>> & {
    displayName?: string | null;
  }) | null,
): string {
  return resolvePersonVisibleName(person) || '—';
}
