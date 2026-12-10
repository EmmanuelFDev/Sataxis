import type { EntityId } from '@/shared/entityId';
import type { GovernedOperationSummary } from './governedOperationSchema';

export const GOVERNED_RESOURCE_TYPES = [
  'Tribe',
  'Squad',
  'Chapter',
  'Guild',
  'AgileRole',
  'AgileStructureRoleConfiguration',
  'Person',
  'LaborRole',
  'Position',
  'BusinessProcess',
  'OrganizationUnitType',
  'CostCenter',
  'OrganizationUnit',
  'ActionGovernancePolicy',
  'AccessGovernancePolicy',
  'PersonOrganizationalAssignment',
  'OrganizationUnitPosition',
  'Account',
  'BusinessApplication',
  'TechnicalPlatform',
  'TechnicalConnection',
  'Connector',
  'TechnicalRole',
  'TechnicalPermission',
  'TechnicalAccessResource',
  'CertificationCampaign',
  'CertificationCampaignRun',
  'AccessDeviation',
  'AccessPolicyException',
  'SoDRule',
  'ReportDefinition',
  'ReportRun',
  'ScheduledJob',
  'SysUser',
  'SysGroup',
  'SysRole',
] as const;

export type GovernedResourceType = typeof GOVERNED_RESOURCE_TYPES[number];

export const GOVERNED_RELATION_TYPES = [
  'AccessChangeTask',
  'AccessRemediationTask',
  'AccountTechnicalConnection',
  'ApplicationConnectorAccountRecipient',
  'BusinessApplicationConnector',
  'OrganizationUnitPositionLaborRole',
  'PersonAdditionalLaborRoleAssignment',
  'PersonAgileRoleAssignment',
  'PositionLaborRole',
] as const;

export type GovernedRelationType = typeof GOVERNED_RELATION_TYPES[number];

export const GOVERNED_REALTIME_ENTITY_TYPES = [
  'AccountRecipientRetentionPolicy',
  ...GOVERNED_RESOURCE_TYPES,
  ...GOVERNED_RELATION_TYPES,
  'Company',
  'MatrixGroup',
  'MatrixTemplate',
  'SecurityMatrix',
] as const;

export type GovernedRealtimeEntityType = typeof GOVERNED_REALTIME_ENTITY_TYPES[number];

export interface GovernedResourceState {
  entityId: EntityId;
  isDeleted: boolean;
  governedOperations: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  creationPending?: boolean;
}
