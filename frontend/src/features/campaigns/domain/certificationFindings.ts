import type { CertificationAccessDeviationDto, CertificationEvaluationDto } from '@/features/certification-process/domain/certificationExecution.types';
import { t } from '@/utils/display';
import { SHOW_ORPHAN_REFERENCES } from '@/shared/constants/orphanPresentation';
import { SHOW_FORBIDDEN_REFERENCES } from '@/shared/constants/forbiddenPresentation';
import {
  normalizeCriticality,
  translateCriticalityText,
  type CanonicalCriticality,
} from '@/shared/ui/Pill/CriticidadIndicator';
import { certificationExplanation } from './certificationAccessPresentation';
import { normalizeSearchText } from '@/shared/utils/textSearch';

export type CertificationFindingCategory = 'access' | 'account' | 'unresolved';
export type CertificationFindingGrouping = 'type' | 'criticality' | 'person' | 'none';
export type CertificationFindingStatusFilter = 'all' | 'open' | 'closed';
export type CertificationFindingCriticalityFilter = 'all' | Exclude<CanonicalCriticality, 'None'>;
export type CertificationFindingRow = CertificationAccessDeviationDto & {
  category: CertificationFindingCategory;
  criticalityLabel: string;
  statusLabel: string;
  resultTitle: string;
  explanation: string;
  recommendationLabel: string;
  applicationLabel: string;
  searchText: string;
};
export type CertificationFindingFilters = {
  category: 'all' | CertificationFindingCategory;
  criticality: CertificationFindingCriticalityFilter;
  application: string;
  person: string;
  status: CertificationFindingStatusFilter;
};
export const EMPTY_FINDING_FILTERS: CertificationFindingFilters = {
  category: 'all', criticality: 'all', application: 'all', person: 'all', status: 'all',
};
export const FINDING_CATEGORY_LABELS: Record<CertificationFindingCategory, string> = {
  access: 'Desvíos de accesos', account: 'Desvíos de Cuentas', unresolved: 'Tipo sin identificar',
};
export const FINDING_CATEGORY_ORDER: readonly CertificationFindingCategory[] = ['access', 'account', 'unresolved'];

export function normalizeFindingSearch(value: string): string {
  return normalizeSearchText(value);
}

function resultLabel(category: CertificationFindingCategory, result: string): string {
  const subject = category === 'account' ? 'Cuenta' : category === 'access' ? 'Acceso' : 'Elemento';
  switch (result.toLowerCase()) {
    case 'missing': case 'missingrequiredaccess': return `${subject} faltante`;
    case 'excess': case 'unauthorizedaccess': return `${subject} excedente`;
    case 'forbidden': case 'forbiddenaccess': return SHOW_FORBIDDEN_REFERENCES
      ? `${subject} ${category === 'account' ? 'prohibida' : 'prohibido'}`
      : category === 'unresolved' ? 'Desvío registrado' : `Desvío de ${category === 'account' ? 'Cuenta' : 'acceso'}`;
    case 'orphan': case 'orphanaccount': return SHOW_ORPHAN_REFERENCES
      ? `${subject} ${category === 'account' ? 'huérfana' : 'huérfano'}`
      : category === 'unresolved' ? 'Desvío registrado' : `Desvío de ${category === 'account' ? 'Cuenta' : 'acceso'}`;
    case 'unmapped': case 'unmappedaccess': return `${subject} sin mapear`;
    default: return category === 'unresolved' ? 'Desvío registrado' : `Desvío de ${category === 'account' ? 'Cuenta' : 'acceso'}`;
  }
}

const ACTIVE_FINDING_STATUSES = new Set(['Open', 'InReview', 'PendingRemediation']);
const CLOSED_FINDING_STATUSES = new Set(['Remediated', 'FalsePositive', 'AcceptedRisk', 'Closed']);

function matchesFindingStatus(status: string, filter: CertificationFindingStatusFilter): boolean {
  if (filter === 'all') return true;
  if (filter === 'open') return ACTIVE_FINDING_STATUSES.has(status);
  return CLOSED_FINDING_STATUSES.has(status);
}

export function buildCertificationFindings(
  deviations: readonly CertificationAccessDeviationDto[],
  evaluations: readonly Pick<CertificationEvaluationDto, 'certificationItemId' | 'accessKind'>[],
): CertificationFindingRow[] {
  const kinds = new Map<string, string | null>();
  for (const evaluation of evaluations) {
    if (evaluation.certificationItemId == null) continue;
    const key = String(evaluation.certificationItemId).toLowerCase();
    const previous = kinds.get(key);
    kinds.set(key, previous !== undefined && previous !== evaluation.accessKind ? null : evaluation.accessKind);
  }
  return deviations.map(deviation => {
    const kind = kinds.get(String(deviation.itemId).toLowerCase());
    const category: CertificationFindingCategory = kind === 'PlatformAccount' ? 'account'
      : kind === 'TechnicalRole' || kind === 'TechnicalPermission' ? 'access' : 'unresolved';
    const canonicalCriticality = normalizeCriticality(deviation.severity);
    const criticalityLabel = canonicalCriticality === 'None'
      ? 'Sin criticidad'
      : translateCriticalityText(canonicalCriticality);
    const statusLabel = deviation.status === 'Open' ? 'Abierto' : t(deviation.status) || 'Sin estado';
    const accessName = deviation.accessDisplayName || deviation.accountName || 'Elemento sin identificar';
    const accessLabel = category === 'access' && deviation.accessCode && !accessName.includes(deviation.accessCode)
      ? `${accessName} (${deviation.accessCode})` : accessName;
    const resultTitle = `${resultLabel(category, deviation.findingType || deviation.type)}: ${accessLabel}`;
    const explanation = certificationExplanation(deviation.description || deviation.justification);
    const recommendationLabel = deviation.recommendation ? t(deviation.recommendation) : 'Revisar el desvío y su evidencia.';
    const applicationLabel = deviation.applicationName || 'Sin Aplicación identificada';
    const searchText = normalizeFindingSearch([
      deviation.deviationNumber, deviation.personDisplayName, deviation.employeeNumber, deviation.accountName,
      accessName, deviation.accessCode, applicationLabel, resultTitle, explanation,
      recommendationLabel, criticalityLabel, statusLabel, FINDING_CATEGORY_LABELS[category],
    ].join(' '));
    return { ...deviation, category, criticalityLabel, statusLabel, resultTitle, explanation, recommendationLabel, applicationLabel, searchText };
  });
}

export function filterCertificationFindings(rows: readonly CertificationFindingRow[], filters: CertificationFindingFilters, search: string) {
  const terms = normalizeFindingSearch(search).split(/\s+/).filter(Boolean);
  return rows.filter(row => (filters.category === 'all' || row.category === filters.category)
    && (filters.criticality === 'all' || normalizeCriticality(row.severity) === filters.criticality)
    && (filters.application === 'all' || row.businessApplicationPublicId === filters.application)
    && (filters.person === 'all' || row.personPublicId === filters.person)
    && matchesFindingStatus(row.status, filters.status)
    && terms.every(term => row.searchText.includes(term)));
}
