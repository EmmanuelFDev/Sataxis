import type { CertificationPersonContextSnapshot } from '@/features/campaigns/domain/campaignTypes';
import { formatUtcInSystemTimeZone } from '@/services/systemTimeZone';

export function pdfDate(value: string | null | undefined, zone: string) {
  return value ? formatUtcInSystemTimeZone(value, zone) : '—';
}
export const pdfNumber = (value: number) => value.toLocaleString('es-AR');
export const pdfLines = (...values: (string | null | undefined)[]) => values.filter(value => value != null && value !== '').join('\n');
export const pdfPersonAnchor = (id: string) => `persona-${id}`;
export function pdfFormalContext(person: CertificationPersonContextSnapshot) {
  return person.formalAssignments.map(row => `${row.positionName} · ${row.organizationPath.map(part => part.name).join(' > ')}${row.isPrimary ? ' (principal)' : ''}`).join('\n') || 'Sin asignaciones formales';
}
export function pdfLaborContext(person: CertificationPersonContextSnapshot) {
  return person.laborRoles.map(row => `${row.name} (${row.code})\n${row.origins.map(origin => origin.sourceName).join(' · ')}`).join('\n') || 'Sin roles laborales';
}
export function pdfAgileContext(person: CertificationPersonContextSnapshot) {
  return person.agileRoles.map(row => `${row.structureType} · ${row.tribeName ? row.tribeName + ' > ' : ''}${row.structureName} · ${row.agileRoleName}`).join('\n') || 'Sin asignaciones Agile';
}
