import { entityListNavigation } from '@/shared/navigation/entityListNavigation';
import { certificationCampaignEditorNavigation, certificationRunNavigation, certificationItemNavigation } from '@/features/certification-process/domain/certificationCampaignsNavigation';
import { scheduledJobNavigation } from '@/features/worker-operations/domain/scheduledProcessesNavigation';
import type { NotificationResourceLink } from './notificationTypes';

const NOTIFICATION_RESOURCE_KIND_LABELS: Record<NotificationResourceLink['kind'], string> = {
  actionGovernancePolicy: 'Política de cambio',
  accessGovernancePolicy: 'Política de acceso',
  accessDeviation: 'Desvío de acceso',
  account: 'Cuenta',
  agileRole: 'Rol Agile',
  application: 'Aplicación',
  businessProcess: 'Proceso de negocio',
  certificationCampaign: 'Campaña de certificación',
  certificationRun: 'Ejecución de certificación',
  certificationItem: 'Ítem de certificación',
  chapter: 'Chapter',
  connector: 'Conector',
  connectorRun: 'Ejecución del conector',
  costCenter: 'Centro de costo',
  guild: 'Guild',
  laborRole: 'Rol laboral',
  organizationUnit: 'Unidad organizativa',
  organizationUnitType: 'Tipo de unidad',
  person: 'Identidad',
  position: 'Posición',
  reportDefinition: 'Reporte',
  reportRun: 'Ejecución del reporte',
  roleConfiguration: 'Configuración Agile',
  scheduledJob: 'Proceso programado',
  sodRule: 'Regla SoD',
  squad: 'Squad',
  sysGroup: 'Grupo del sistema',
  sysRole: 'Rol del sistema',
  sysUser: 'Usuario del sistema',
  technicalConnection: 'Conexión técnica',
  technicalPermission: 'Permiso técnico',
  technicalPlatform: 'Plataforma técnica',
  technicalRole: 'Rol técnico',
  tribe: 'Tribe',
};

const FEMININE_RESOURCE_KINDS = new Set<NotificationResourceLink['kind']>([
  'actionGovernancePolicy',
  'accessGovernancePolicy',
  'account',
  'application',
  'certificationCampaign',
  'certificationRun',
  'connectorRun',
  'organizationUnit',
  'person',
  'position',
  'reportRun',
  'roleConfiguration',
  'sodRule',
  'technicalConnection',
  'technicalPlatform',
  'tribe',
]);

export function notificationResourceKindLabel(kind: NotificationResourceLink['kind']) {
  return NOTIFICATION_RESOURCE_KIND_LABELS[kind];
}

export function notificationResourceArticle(kind: NotificationResourceLink['kind']): 'el' | 'la' {
  return FEMININE_RESOURCE_KINDS.has(kind) ? 'la' : 'el';
}

export function notificationResourceNavigation(resource: NotificationResourceLink) {
  switch (resource.kind) {
    case 'sodRule': return null;
    case 'certificationCampaign': return certificationCampaignEditorNavigation(resource.id, 'view');
    case 'certificationRun': return certificationRunNavigation(resource.id);
    case 'certificationItem': return resource.parentId ? certificationItemNavigation(resource.parentId, resource.id) : null;
    case 'accessDeviation': return { to: '/accessdeviations', state: { deviationId: resource.id, tab: 'deviations', mode: 'view' as const } };
    case 'scheduledJob': return scheduledJobNavigation(resource.id, 'view');
    case 'reportRun': return { to: '/reportruns', state: { reportRunId: resource.id, mode: 'view' as const } };
    case 'reportDefinition': return { to: '/reports', state: { reportDefinitionId: resource.id, mode: 'view' as const } };
    case 'connectorRun': return resource.parentId
      ? { to: '/connectors', state: { connectorId: resource.parentId, connectorRunId: resource.id, mode: 'view' as const } }
      : null;
    default: return entityListNavigation({ kind: resource.kind, id: resource.id });
  }
}
