import type {
  CertificationAgileRoleContext,
  CertificationFormalAssignmentContext,
  CertificationPersonAccess,
  CertificationPersonResultStatus,
} from './campaignTypes';
import { SHOW_ORPHAN_REFERENCES } from '@/shared/constants/orphanPresentation';
import { SHOW_FORBIDDEN_REFERENCES } from '@/shared/constants/forbiddenPresentation';

export const CERTIFICATION_PERSON_STATUS_LABELS: Record<CertificationPersonResultStatus, string> = {
  CertifiedWithoutFindings: 'Certificadas sin desvíos',
  WithFindings: 'Con desvíos',
  CoverageIncomplete: 'Cobertura incompleta',
  NoApplicableAccess: 'Conforme (sin accesos aplicables)',
};

export const CERTIFICATION_PERSON_STATUS_DESCRIPTIONS: Record<CertificationPersonResultStatus, string> = {
  CertifiedWithoutFindings: 'Evaluación completa y sin desvíos de accesos ni de Cuentas dentro del alcance.',
  WithFindings: 'Evaluación completa con al menos un desvío de accesos o de Cuentas dentro del alcance.',
  CoverageIncomplete: 'Falta evidencia o existen incidencias que impiden completar la evaluación. Puede haber accesos conformes y desvíos conocidos.',
  NoApplicableAccess: 'Identidad conforme: evaluación completa, sin desvíos de Cuentas u otros controles y sin accesos necesarios dentro del alcance.',
};

export const CERTIFICATION_ACCESS_COMPARISON_LABELS: Record<string, string> = {
  Compliant: 'Conforme',
  Missing: 'Faltante',
  Excess: 'Excesivo',
  Forbidden: SHOW_FORBIDDEN_REFERENCES ? 'Prohibido' : 'Desvío registrado',
  Orphan: SHOW_ORPHAN_REFERENCES ? 'Huérfano' : 'Desvío registrado',
  Unmapped: 'Sin correspondencia',
  NotApplicable: 'No aplicable',
  NotEvaluable: 'No evaluable',
};

export function personStatusGlow(status: CertificationPersonResultStatus) {
  if (status === 'CertifiedWithoutFindings' || status === 'NoApplicableAccess') return 'emerald';
  if (status === 'WithFindings') return 'amber';
  if (status === 'CoverageIncomplete') return 'zinc';
  return 'slate';
}

export function accessComparisonGlow(value: string) {
  if (value === 'Compliant') return 'emerald';
  if (value === 'NotEvaluable') return 'purple';
  if (value === 'NotApplicable' || value === 'Unmapped') return 'amber';
  return 'rose';
}

export function primaryFormalAssignment(rows: CertificationFormalAssignmentContext[]) {
  return rows.find(row => row.isPrimary) ?? rows[0];
}

export function summarize(values: string[], empty: string) {
  if (values.length === 0) return empty;
  return values.length <= 2 ? values.join(', ') : `${values.slice(0, 2).join(', ')} +${values.length - 2}`;
}

export function agileRoleSummary(rows: CertificationAgileRoleContext[]) {
  const main = rows
    .filter(row => ['tribe', 'squad'].includes(row.structureType.toLowerCase()))
    .map(row => `${row.structureType.toLowerCase() === 'squad' && row.tribeName ? `${row.tribeName} > ` : ''}${row.structureName} · ${row.agileRoleName}`);
  return summarize(main, 'Sin Tribe/Squad');
}

export function secondaryAgileRoleSummary(rows: CertificationAgileRoleContext[]) {
  const chapters = rows.filter(row => row.structureType.toLowerCase() === 'chapter').length;
  const guilds = rows.filter(row => row.structureType.toLowerCase() === 'guild').length;
  return `${chapters} Chapters · ${guilds} Guilds`;
}

export function accessApplicationLabel(access: CertificationPersonAccess) {
  return access.applicationName
    || access.recipientResolution?.businessApplicationName
    || access.technicalPlatformName
    || 'Sin aplicación';
}

export function accessConnectorLabel(access: CertificationPersonAccess) {
  const knownName = access.recipientResolution?.connectorName
    || access.recipientResolution?.connectorCode
    || access.connectorName;
  if (knownName?.trim()) return knownName;
  const prefix = access.accessKind === 'AccountDiscovery'
    ? 'DISCOVERY_'
    : access.accessKind === 'EvidenceCoverage' ? 'EVIDENCE_' : '';
  if (prefix && access.accessCode.startsWith(prefix)) {
    return `Conector ${access.accessCode.slice(prefix.length)}`;
  }
  return 'Sin Conector identificado';
}

export function effectiveCapabilitiesLabel(access: CertificationPersonAccess) {
  const names = (access.effectiveCapabilities ?? [])
    .map(capability => capability.name || capability.code)
    .filter(Boolean);
  if (names.length === 0) return 'Sin capacidades derivadas';
  return names.length <= 3 ? names.join(', ') : `${names.slice(0, 3).join(', ')} +${names.length - 3}`;
}

export function accessSortValues(access: CertificationPersonAccess, field: string) {
  if (field === 'explanation') return [access.evaluationExplanation.trim() || null];
  if (field === 'access') return [access.accessDisplayName, access.accessCode];
  if (field === 'recipient') return [accessApplicationLabel(access), accessConnectorLabel(access)];
  if (field === 'comparison') {
    return [CERTIFICATION_ACCESS_COMPARISON_LABELS[access.accessComparisonResult] ?? access.accessComparisonResult];
  }
  return [null];
}
