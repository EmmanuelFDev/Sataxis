import { EntityId } from '@/shared/entityId';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import type { CertificationCampaignRunLiveProgressDto } from './domain/certificationExecution.types';
import { utcToSystemDateTimeInput } from '../../services/systemTimeZone';
import type { EnterpriseLookupItem } from '../catalog/EnterpriseLookupPicker';
import {
  certificationDimensionLabels,
  certificationScopeOrientations,
  validateCertificationScopeDefinition,
  type CertificationScopeDefinition,
  type CertificationScopeOrientation,
  type OrganizationalDimensionType,
  type TechnicalDimensionType,
} from './certificationScopeDefinition';

export type ExecutionMode = 'RunNow' | 'ScheduleOnce' | 'Recurring';
export type RecurrenceFrequency = 'Daily' | 'Weekly' | 'Monthly' | 'Annual';
export type RecurrenceWeekDay = 'Sunday' | 'Monday' | 'Tuesday' | 'Wednesday' | 'Thursday' | 'Friday' | 'Saturday';
export type RecurrenceDayMode = 'DayOfMonth' | 'Relative';
export type RecurrenceWeekOrdinal = 'First' | 'Second' | 'Third' | 'Fourth' | 'Last';
export type CertificationCampaignRecurrenceStatus = '' | 'Active' | 'Paused' | 'Cancelled' | 'Completed';
export type ScopeSide = 'organizational' | 'technical';
export type SelectionKind = 'included' | 'excluded';
export type OrganizationalDimensionState = { key: string; type: OrganizationalDimensionType; includedItems: EnterpriseLookupItem[]; excludedItems: EnterpriseLookupItem[]; includeDescendants: boolean };
export type TechnicalDimensionState = { key: string; type: TechnicalDimensionType; includedItems: EnterpriseLookupItem[]; excludedItems: EnterpriseLookupItem[] };
export type ScopeDefinitionState = { orientation: CertificationScopeOrientation; organizationalAll: boolean; organizationalDimensions: OrganizationalDimensionState[]; technicalAll: boolean; technicalDimensions: TechnicalDimensionState[] };
export const CERTIFICATION_CAMPAIGN_STATUSES = {
  Draft: 'Draft',
  Scheduled: 'Scheduled',
  Running: 'Running',
  Paused: 'Paused',
  PendingVerification: 'PendingVerification',
  Completed: 'Completed',
  Cancelled: 'Cancelled',
  Failed: 'Failed',
} as const;

export type CertificationCampaignStatus =
  (typeof CERTIFICATION_CAMPAIGN_STATUSES)[keyof typeof CERTIFICATION_CAMPAIGN_STATUSES];

export const CAMPAIGN_PENDING_EXECUTION_STATUS = 'PendingExecution' as const;
export type CampaignDisplayStatus = CertificationCampaignStatus | typeof CAMPAIGN_PENDING_EXECUTION_STATUS;

export const CERTIFICATION_CAMPAIGN_STATUS_FILTER_OPTIONS = [
  { label: 'Todos', value: 'all' },
  { label: 'Borrador', value: CERTIFICATION_CAMPAIGN_STATUSES.Draft },
  { label: 'Programadas', value: CERTIFICATION_CAMPAIGN_STATUSES.Scheduled },
  { label: 'En espera', value: CAMPAIGN_PENDING_EXECUTION_STATUS },
  { label: 'En ejecución', value: CERTIFICATION_CAMPAIGN_STATUSES.Running },
  { label: 'Pausadas', value: CERTIFICATION_CAMPAIGN_STATUSES.Paused },
  { label: 'Pendientes de verificación', value: CERTIFICATION_CAMPAIGN_STATUSES.PendingVerification },
  { label: 'Finalizadas', value: CERTIFICATION_CAMPAIGN_STATUSES.Completed },
  { label: 'Canceladas', value: CERTIFICATION_CAMPAIGN_STATUSES.Cancelled },
  { label: 'Fallidas', value: CERTIFICATION_CAMPAIGN_STATUSES.Failed },
] as const;
export type CertificationCampaignStatusFilter = 'all' | CampaignDisplayStatus;

export function isCertificationCampaignStatusFilter(value: string): value is CertificationCampaignStatusFilter {
  return CERTIFICATION_CAMPAIGN_STATUS_FILTER_OPTIONS.some(option => option.value === value);
}

export const CAMPAIGN_STATUS_CONFIG: Record<
  CertificationCampaignStatus,
  { label: string; variant: 'slate' | 'emerald' | 'amber' | 'blue' | 'purple' | 'rose' }
> = {
  [CERTIFICATION_CAMPAIGN_STATUSES.Draft]: { label: 'Borrador', variant: 'slate' },
  [CERTIFICATION_CAMPAIGN_STATUSES.Scheduled]: { label: 'Programada', variant: 'blue' },
  [CERTIFICATION_CAMPAIGN_STATUSES.Running]: { label: 'En ejecución', variant: 'emerald' },
  [CERTIFICATION_CAMPAIGN_STATUSES.Paused]: { label: 'Pausada', variant: 'amber' },
  [CERTIFICATION_CAMPAIGN_STATUSES.PendingVerification]: { label: 'Pendiente de verificación', variant: 'purple' },
  [CERTIFICATION_CAMPAIGN_STATUSES.Completed]: { label: 'Finalizada', variant: 'emerald' },
  [CERTIFICATION_CAMPAIGN_STATUSES.Cancelled]: { label: 'Cancelada', variant: 'slate' },
  [CERTIFICATION_CAMPAIGN_STATUSES.Failed]: { label: 'Fallida', variant: 'rose' },
};

export interface PreviewPerson {
  id: EntityId;
  name: string;
  employeeNumber: string;
  email: string;
  primaryPositionName: string | null;
  status: string;
}

export interface PreviewAccount {
  id: EntityId;
  username: string;
  status: string;
  accountType: string;
  isPrivileged: boolean;
  person: string;
}

export interface PreviewExpectedAccess {
  id?: EntityId;
  type: string;
  code: string;
  name: string;
  criticality: string;
}

export interface PreviewConnector {
  id: EntityId;
  code: string;
  name: string;
  status: string;
  type: string;
  supportsRemediation: boolean;
}

export interface PreviewApplication {
  id: EntityId;
  code: string;
  name: string;
  status: string;
  criticality: string;
}

export interface PreviewResponse {
  scope: string;
  persons: PreviewPerson[];
  accounts: PreviewAccount[];
  expectedRows: PreviewExpectedAccess[];
  expectedRowsTotal: number;
  connectors: PreviewConnector[];
  applications: PreviewApplication[];
  warnings: string[];
}

export type CampaignRow = {
  id: EntityId;
  rowVersion: string;
  activeRunId?: EntityId | null;
  activeRunProgress?: CertificationCampaignRunLiveProgressDto | null;
  code: string;
  name: string;
  status: CertificationCampaignStatus;
  executionMode: ExecutionMode;
  startDate: string | null;
  endDate: string | null;
  companyId: EntityId | null;
  ownerPersonId: EntityId | null;
  versionNumber: number;
  recurrenceFrequency: RecurrenceFrequency | '';
  recurrenceWeekDay: RecurrenceWeekDay | '';
  recurrenceDayMode: RecurrenceDayMode | '';
  recurrenceDayOfMonth: number | null;
  recurrenceWeekOrdinal: RecurrenceWeekOrdinal | '';
  recurrenceMonthInterval: number;
  recurrenceMonth: number | null;
  recurrenceStartLocal: string | null;
  recurrenceEndLocalDate: string | null;
  recurrenceMaxOccurrences: number | null;
  recurrenceRevision: number;
  recurrenceGeneratedOccurrences: number;
  recurrenceStatus: CertificationCampaignRecurrenceStatus;
  nextOccurrenceAt: string | null;
  nextExecutionAt?: string | null;
  cronExpression: string;
  scheduleDescription: string | null;
  canManage?: boolean;
  manageBlockReason?: string | null;
  canEdit: boolean;
  editBlockReason: string | null;
  deletionPending: boolean;
  deletionTaskId: string | null;
  canDelete: boolean;
  deleteBlockReason: string | null;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
};

export const CAMPAIGN_EXECUTION_MODE_ORDER: readonly ExecutionMode[] = [
  'RunNow',
  'ScheduleOnce',
  'Recurring',
];

export function resolveCampaignExecutionMode(
  campaign: Pick<CampaignRow, 'executionMode' | 'recurrenceFrequency' | 'status'>
): ExecutionMode {
  if (campaign.executionMode === 'RunNow' ||
      campaign.executionMode === 'ScheduleOnce' ||
      campaign.executionMode === 'Recurring') {
    return campaign.executionMode;
  }
  if (campaign.recurrenceFrequency) return 'Recurring';
  if (campaign.status === CERTIFICATION_CAMPAIGN_STATUSES.Scheduled) return 'ScheduleOnce';
  return 'RunNow';
}
export type DraftCampaign = {
  id: EntityId;
  code: string;
  name: string;
  description: string;
  status: CertificationCampaignStatus;
  endDate: string | null;
  companyId: EntityId | null;
  ownerPersonId: EntityId | null;
  owner: EnterpriseLookupItem | null;
  versionNumber: number;
  executionMode: ExecutionMode;
  startAt: string | null;
  recurrenceFrequency: RecurrenceFrequency | '';
  recurrenceWeekDay: RecurrenceWeekDay | '';
  recurrenceDayMode: RecurrenceDayMode | '';
  recurrenceDayOfMonth: number | null;
  recurrenceWeekOrdinal: RecurrenceWeekOrdinal | '';
  recurrenceMonthInterval: number;
  recurrenceMonth: number | null;
  recurrenceStartLocal: string | null;
  recurrenceEndLocalDate: string | null;
  recurrenceMaxOccurrences: number | null;
  rowVersion: string;
};
export type DraftOrganizationalDimension = { type: OrganizationalDimensionType; includeDescendants: boolean; includedItems: EnterpriseLookupItem[]; excludedItems: EnterpriseLookupItem[] };
export type DraftTechnicalDimension = { type: TechnicalDimensionType; includedItems: EnterpriseLookupItem[]; excludedItems: EnterpriseLookupItem[] };
export type DraftScopeDefinition = { orientation: CertificationScopeOrientation; organizationalSelection: { all: boolean; dimensions: DraftOrganizationalDimension[] }; technicalSelection: { all: boolean; dimensions: DraftTechnicalDimension[] } };
export type DraftEditResponse = {
  campaign: DraftCampaign;
  scopeDefinition: DraftScopeDefinition;
  canEdit: boolean;
  cloneOnly: boolean;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  editBlockReason?: string | null;
};

export interface CertificationCampaignPayload {
  sourceCampaignId?: EntityId;
  requestId: string;
  reason?: string;
  scopeDefinition: CertificationScopeDefinition;
  campaignName: string;
  description?: string;
  ownerPersonId?: EntityId;
  executionMode: ExecutionMode;
  startAt?: string;
  scheduleType?: 'Once' | 'Recurring';
  recurrenceFrequency?: RecurrenceFrequency;
  recurrenceWeekDay?: RecurrenceWeekDay;
  recurrenceDayMode?: RecurrenceDayMode;
  recurrenceDayOfMonth?: number;
  recurrenceWeekOrdinal?: RecurrenceWeekOrdinal;
  recurrenceMonthInterval?: number;
  recurrenceMonth?: number;
  recurrenceStartLocal?: string;
  recurrenceEndLocalDate?: string;
  recurrenceMaxOccurrences?: number;
  remediationMode: 'None';
  rowVersion?: string;
}
export type DimensionDefinition<T extends string> = { type: T; label: string; text: string; minimum?: number };

export const organizationalDimensions: DimensionDefinition<OrganizationalDimensionType>[] = [
  { type: 'Company', label: certificationDimensionLabels.Company, text: 'Identidades activas pertenecientes a la Empresa.' },
  { type: 'OrganizationUnit', label: certificationDimensionLabels.OrganizationUnit, text: 'Gerencia, área, departamento, sucursal u otro nodo, con descendientes opcionales.' },
  { type: 'Position', label: certificationDimensionLabels.Position, text: 'Identidades que ocupan una posición vigente.' },
  { type: 'LaborRole', label: certificationDimensionLabels.LaborRole, text: 'Identidades que reciben el Rol Laboral directa o indirectamente.' },
  { type: 'Person', label: certificationDimensionLabels.Person, text: 'Búsqueda por nombre, apellido, correo o legajo.', minimum: 2 },
  { type: 'Tribe', label: certificationDimensionLabels.Tribe, text: 'Identidades asignadas a la Tribe.' },
  { type: 'Squad', label: certificationDimensionLabels.Squad, text: 'Identidades asignadas al Squad.' },
  { type: 'Chapter', label: certificationDimensionLabels.Chapter, text: 'Identidades asignadas al Chapter.' },
  { type: 'Guild', label: certificationDimensionLabels.Guild, text: 'Identidades asignadas al Guild.' },
  { type: 'AgileRole', label: certificationDimensionLabels.AgileRole, text: 'Identidades con el Rol Agile vigente.' },
];

export const technicalDimensions: DimensionDefinition<TechnicalDimensionType>[] = [
  { type: 'TechnicalPlatform', label: certificationDimensionLabels.TechnicalPlatform, text: 'Incluye las Aplicaciones y los Permisos pertenecientes a la Plataforma.' },
  { type: 'Application', label: certificationDimensionLabels.Application, text: 'Incluye todos los Permisos pertenecientes a la Aplicación.' },
  { type: 'Connector', label: certificationDimensionLabels.Connector, text: 'Incluye los Roles y Permisos técnicos administrados por el Conector.' },
  { type: 'TechnicalRole', label: certificationDimensionLabels.TechnicalRole, text: 'Incluye los Permisos directos e heredados del Rol técnico.' },
  { type: 'TechnicalPermission', label: certificationDimensionLabels.TechnicalPermission, text: 'Incluye únicamente los Permisos técnicos seleccionados.' },
];

export const organizationalDimensionsByType = new Map(organizationalDimensions.map((item) => [item.type, item]));
export const technicalDimensionsByType = new Map(technicalDimensions.map((item) => [item.type, item]));

export function newOrganizationalDimension(type: OrganizationalDimensionType = 'OrganizationUnit'): OrganizationalDimensionState {
  return { key: key(), type, includedItems: [], excludedItems: [], includeDescendants: true };
}

export function newTechnicalDimension(type: TechnicalDimensionType = 'TechnicalPlatform'): TechnicalDimensionState {
  return { key: key(), type, includedItems: [], excludedItems: [] };
}

export function newScopeDefinitionState(): ScopeDefinitionState {
  return {
    orientation: certificationScopeOrientations.organizationalToTechnical,
    organizationalAll: false,
    organizationalDimensions: [newOrganizationalDimension()],
    technicalAll: false,
    technicalDimensions: [newTechnicalDimension()],
  };
}

export function buildScopeDefinition(
  state: ScopeDefinitionState
): CertificationScopeDefinition {
  return {
    orientation: state.orientation,
    organizationalSelection: {
      all: state.organizationalAll,
      dimensions: state.organizationalDimensions
        .filter(
          (dimension) =>
            dimension.includedItems.length > 0 ||
            dimension.excludedItems.length > 0
        )
        .map((dimension) => ({
          type: dimension.type,
          includedIds: dimension.includedItems.map((item) => item.id),
          excludedIds: dimension.excludedItems.map((item) => item.id),
          includeDescendants:
            dimension.type === 'OrganizationUnit' &&
            dimension.includeDescendants,
        })),
    },
    technicalSelection: {
      all: state.technicalAll,
      dimensions: state.technicalDimensions
        .filter(
          (dimension) =>
            dimension.includedItems.length > 0 ||
            dimension.excludedItems.length > 0
        )
        .map((dimension) => ({
          type: dimension.type,
          includedIds: dimension.includedItems.map((item) => item.id),
          excludedIds: dimension.excludedItems.map((item) => item.id),
        })),
    },
  };
}

export function scopeDefinitionIsComplete(state: ScopeDefinitionState) {
  return validateCertificationScopeDefinition(buildScopeDefinition(state)).length === 0;
}

export function scopeDefinitionSummary(state: ScopeDefinitionState) {
  const organizationalCount = state.organizationalDimensions.reduce((total, dimension) => total + dimension.includedItems.length, 0);
  const technicalCount = state.technicalDimensions.reduce((total, dimension) => total + dimension.includedItems.length, 0);
  const organizational = state.organizationalAll ? 'Todas las Identidades' : `Selección organizativa (${organizationalCount})`;
  const technical = state.technicalAll ? 'Todos los elementos técnicos' : `Selección técnica (${technicalCount})`;
  return state.orientation === certificationScopeOrientations.organizationalToTechnical
    ? `${organizational} → ${technical}`
    : `${technical} → ${organizational}`;
}

export function localDateTimeAfter(hours: number, utcNow: string, ianaTimeZone: string) { return utcToSystemDateTimeInput(new Date(new Date(utcNow).getTime() + hours * 60 * 60 * 1000), ianaTimeZone); }
export function text(value: unknown) { return value === undefined || value === null || value === '' ? '—' : String(value); }
function key() { return crypto.randomUUID(); }
