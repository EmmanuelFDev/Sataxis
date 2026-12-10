import type { GovernedRealtimeEntityType } from '@/shared/governed-operations/governedResourceState.types';

/** El acceso esperado puede cambiar sin cambiar la definición de la Persona. */
export const PERSON_ACCESS_MODEL_CHANGE_TYPES = [
  'AccountRecipientRetentionPolicy',
  'Position', 'LaborRole', 'OrganizationUnit', 'OrganizationUnitPosition',
  'PositionLaborRole', 'OrganizationUnitPositionLaborRole',
  'Tribe', 'Squad', 'Chapter', 'Guild', 'AgileRole', 'AgileStructureRoleConfiguration',
  'TechnicalRole', 'TechnicalPermission', 'BusinessApplication', 'BusinessApplicationConnector',
  'Connector', 'TechnicalConnection', 'TechnicalPlatform', 'AccessPolicyException',
  'AccessRemediationTask', 'CertificationCampaign', 'CertificationCampaignRun',
] as const satisfies readonly GovernedRealtimeEntityType[];

/**
 * Una fila de Persona proyecta trabajo propio y de sus relaciones. Cualquiera
 * de estos cambios debe reconciliar la misma Persona por ID, sin volver a pedir
 * la página completa.
 */
export const PERSON_GOVERNED_REALTIME_CHANGE_TYPES = [
  'Person',
  'PersonOrganizationalAssignment',
  'PersonAdditionalLaborRoleAssignment',
  'PersonAgileRoleAssignment',
  'Account',
  'AccountTechnicalConnection',
] as const satisfies readonly GovernedRealtimeEntityType[];
