import type { EntityId } from '@/shared/entityId';

export interface CertificationRunIncidentGroup {
  id: string;
  reasonCode: string;
  title: string;
  connectorId: EntityId | null;
  connectorName: string;
  severity: 'Error' | 'Desvío';
  incidentCount: number;
  affectedPeople: number;
  knownAffectedAccesses: number;
  nextStep: string;
}

export interface CertificationRunOverview {
  totalPeople: number;
  certifiedPeople: number;
  peopleWithFindings: number;
  coverageIncompletePeople: number;
  noApplicableAccessPeople: number;
  completelyEvaluatedPeople: number;
  totalAccesses: number;
  evaluatedAccesses: number;
  compliantAccesses: number;
  accessFindings: number;
  notEvaluableAccesses: number;
  notApplicableAccesses: number;
  missingAccesses: number;
  excessAccesses: number;
  forbiddenAccesses: number;
  orphanAccesses: number;
  unmappedAccesses: number;
  nonAccessFindings: number;
  completeEvidenceSources: number;
  partialEvidenceSources: number;
  unavailableEvidenceSources: number;
  notApplicableEvidenceSources: number;
  incidentGroups: CertificationRunIncidentGroup[];
}

export function certificationPercentage(value: number, total: number): string {
  return total > 0
    ? `${(value / total * 100).toLocaleString('es-AR', { maximumFractionDigits: 1 })}%`
    : 'No calculable';
}

export function certificationPercentageNumber(value: number, total: number): number {
  return total > 0
    ? (value / total * 100)
    : 0;
}

export function certificationOverviewAccessMetrics(overview: Omit<CertificationRunOverview, 'incidentGroups'>) {
  return {
    total: overview.totalAccesses, evaluated: overview.evaluatedAccesses,
    compliant: overview.compliantAccesses, missing: overview.missingAccesses,
    excess: overview.excessAccesses, forbidden: overview.forbiddenAccesses,
    orphan: overview.orphanAccesses, unmapped: overview.unmappedAccesses,
    notEvaluable: overview.notEvaluableAccesses,
    findings: overview.accessFindings + overview.nonAccessFindings,
    inconsistencies: [] as string[],
  };
}

export function certificationFindingScopeLabel(overview: Pick<CertificationRunOverview, 'accessFindings' | 'nonAccessFindings'>): string {
  const accesses = `${overview.accessFindings.toLocaleString('es-AR')} de accesos`;
  return overview.nonAccessFindings > 0
    ? `${accesses} · ${overview.nonAccessFindings.toLocaleString('es-AR')} de Cuentas u otros controles`
    : accesses;
}
