import {
  AppWindow,
  BriefcaseBusiness,
  Building2,
  Clock,
  Compass,
  FileCheck2,
  FolderKanban,
  KeyRound,
  Layers,
  Link2,
  Plug,
  Server,
  Shield,
  ShieldCheck,
  User,
  UserCog,
  Users,
  Wallet,
  Workflow,
  type LucideIcon,
} from 'lucide-react';
import type { EntityListNavigationKind } from '@/shared/navigation/entityListNavigation';
import type { GovernedResourceType } from './governedResourceState.types';

export type TrackedEntityAction = 'create' | 'update' | 'delete' | 'activate' | 'deactivate';

export interface EntityOperationToastMeta {
  resourceType: GovernedResourceType;
  singular: string;
  singularLower: string;
  article: 'el' | 'la';
  createdParticiple: 'creado' | 'creada';
  updatedParticiple: 'actualizado' | 'actualizada';
  deletedParticiple: 'eliminado' | 'eliminada';
  activatedParticiple: 'activado' | 'activada';
  deactivatedParticiple: 'desactivado' | 'desactivada';
  viewLabel: string;
  icon?: LucideIcon;
}

export const ENTITY_OPERATION_TOAST_META: Record<EntityListNavigationKind, EntityOperationToastMeta> = {
  person: {
    resourceType: 'Person',
    singular: 'Identidad',
    singularLower: 'identidad',
    article: 'la',
    createdParticiple: 'creada',
    updatedParticiple: 'actualizada',
    deletedParticiple: 'eliminada',
    activatedParticiple: 'activada',
    deactivatedParticiple: 'desactivada',
    viewLabel: 'Ver identidad',
    icon: User,
  },
  connector: {
    resourceType: 'Connector',
    singular: 'Conector',
    singularLower: 'conector',
    article: 'el',
    createdParticiple: 'creado',
    updatedParticiple: 'actualizado',
    deletedParticiple: 'eliminado',
    activatedParticiple: 'activado',
    deactivatedParticiple: 'desactivado',
    viewLabel: 'Ver conector',
    icon: Plug,
  },
  technicalConnection: {
    resourceType: 'TechnicalConnection',
    singular: 'Conexión técnica',
    singularLower: 'conexión técnica',
    article: 'la',
    createdParticiple: 'creada',
    updatedParticiple: 'actualizada',
    deletedParticiple: 'eliminada',
    activatedParticiple: 'activada',
    deactivatedParticiple: 'desactivada',
    viewLabel: 'Ver conexión',
    icon: Link2,
  },
  technicalPlatform: {
    resourceType: 'TechnicalPlatform',
    singular: 'Plataforma técnica',
    singularLower: 'plataforma técnica',
    article: 'la',
    createdParticiple: 'creada',
    updatedParticiple: 'actualizada',
    deletedParticiple: 'eliminada',
    activatedParticiple: 'activada',
    deactivatedParticiple: 'desactivada',
    viewLabel: 'Ver plataforma',
    icon: Server,
  },
  application: {
    resourceType: 'BusinessApplication',
    singular: 'Aplicación',
    singularLower: 'aplicación',
    article: 'la',
    createdParticiple: 'creada',
    updatedParticiple: 'actualizada',
    deletedParticiple: 'eliminada',
    activatedParticiple: 'activada',
    deactivatedParticiple: 'desactivada',
    viewLabel: 'Ver aplicación',
    icon: AppWindow,
  },
  businessProcess: {
    resourceType: 'BusinessProcess',
    singular: 'Proceso de negocio',
    singularLower: 'proceso de negocio',
    article: 'el',
    createdParticiple: 'creado',
    updatedParticiple: 'actualizado',
    deletedParticiple: 'eliminado',
    activatedParticiple: 'activado',
    deactivatedParticiple: 'desactivado',
    viewLabel: 'Ver proceso',
    icon: Workflow,
  },
  costCenter: {
    resourceType: 'CostCenter',
    singular: 'Centro de costo',
    singularLower: 'centro de costo',
    article: 'el',
    createdParticiple: 'creado',
    updatedParticiple: 'actualizado',
    deletedParticiple: 'eliminado',
    activatedParticiple: 'activado',
    deactivatedParticiple: 'desactivado',
    viewLabel: 'Ver centro de costo',
    icon: Wallet,
  },
  organizationUnit: {
    resourceType: 'OrganizationUnit',
    singular: 'Unidad organizativa',
    singularLower: 'unidad organizativa',
    article: 'la',
    createdParticiple: 'creada',
    updatedParticiple: 'actualizada',
    deletedParticiple: 'eliminada',
    activatedParticiple: 'activada',
    deactivatedParticiple: 'desactivada',
    viewLabel: 'Ver unidad',
    icon: Building2,
  },
  organizationUnitType: {
    resourceType: 'OrganizationUnitType',
    singular: 'Tipo de unidad',
    singularLower: 'tipo de unidad',
    article: 'el',
    createdParticiple: 'creado',
    updatedParticiple: 'actualizado',
    deletedParticiple: 'eliminado',
    activatedParticiple: 'activado',
    deactivatedParticiple: 'desactivado',
    viewLabel: 'Ver tipo de unidad',
    icon: Layers,
  },
  position: {
    resourceType: 'Position',
    singular: 'Posición',
    singularLower: 'posición',
    article: 'la',
    createdParticiple: 'creada',
    updatedParticiple: 'actualizada',
    deletedParticiple: 'eliminada',
    activatedParticiple: 'activada',
    deactivatedParticiple: 'desactivada',
    viewLabel: 'Ver posición',
    icon: BriefcaseBusiness,
  },
  laborRole: {
    resourceType: 'LaborRole',
    singular: 'Rol laboral',
    singularLower: 'rol laboral',
    article: 'el',
    createdParticiple: 'creado',
    updatedParticiple: 'actualizado',
    deletedParticiple: 'eliminado',
    activatedParticiple: 'activado',
    deactivatedParticiple: 'desactivado',
    viewLabel: 'Ver rol laboral',
    icon: ShieldCheck,
  },
  account: {
    resourceType: 'Account',
    singular: 'Cuenta',
    singularLower: 'cuenta',
    article: 'la',
    createdParticiple: 'creada',
    updatedParticiple: 'actualizada',
    deletedParticiple: 'eliminada',
    activatedParticiple: 'activada',
    deactivatedParticiple: 'desactivada',
    viewLabel: 'Ver cuenta',
    icon: KeyRound,
  },
  technicalRole: {
    resourceType: 'TechnicalRole',
    singular: 'Rol técnico',
    singularLower: 'rol técnico',
    article: 'el',
    createdParticiple: 'creado',
    updatedParticiple: 'actualizado',
    deletedParticiple: 'eliminado',
    activatedParticiple: 'activado',
    deactivatedParticiple: 'desactivado',
    viewLabel: 'Ver rol técnico',
    icon: Shield,
  },
  technicalPermission: {
    resourceType: 'TechnicalPermission',
    singular: 'Permiso técnico',
    singularLower: 'permiso técnico',
    article: 'el',
    createdParticiple: 'creado',
    updatedParticiple: 'actualizado',
    deletedParticiple: 'eliminado',
    activatedParticiple: 'activado',
    deactivatedParticiple: 'desactivado',
    viewLabel: 'Ver permiso técnico',
    icon: KeyRound,
  },
  sysUser: {
    resourceType: 'SysUser',
    singular: 'Usuario',
    singularLower: 'usuario',
    article: 'el',
    createdParticiple: 'creado',
    updatedParticiple: 'actualizado',
    deletedParticiple: 'eliminado',
    activatedParticiple: 'activado',
    deactivatedParticiple: 'desactivado',
    viewLabel: 'Ver usuario',
    icon: UserCog,
  },
  sysGroup: {
    resourceType: 'SysGroup',
    singular: 'Grupo',
    singularLower: 'grupo',
    article: 'el',
    createdParticiple: 'creado',
    updatedParticiple: 'actualizado',
    deletedParticiple: 'eliminado',
    activatedParticiple: 'activado',
    deactivatedParticiple: 'desactivado',
    viewLabel: 'Ver grupo',
    icon: Users,
  },
  sysRole: {
    resourceType: 'SysRole',
    singular: 'Rol del sistema',
    singularLower: 'rol del sistema',
    article: 'el',
    createdParticiple: 'creado',
    updatedParticiple: 'actualizado',
    deletedParticiple: 'eliminado',
    activatedParticiple: 'activado',
    deactivatedParticiple: 'desactivado',
    viewLabel: 'Ver rol',
    icon: Shield,
  },
  actionGovernancePolicy: {
    resourceType: 'ActionGovernancePolicy',
    singular: 'Política de cambio',
    singularLower: 'política de cambio',
    article: 'la',
    createdParticiple: 'creada',
    updatedParticiple: 'actualizada',
    deletedParticiple: 'eliminada',
    activatedParticiple: 'activada',
    deactivatedParticiple: 'desactivada',
    viewLabel: 'Ver política',
    icon: FileCheck2,
  },
  accessGovernancePolicy: {
    resourceType: 'AccessGovernancePolicy',
    singular: 'Política de acceso',
    singularLower: 'política de acceso',
    article: 'la',
    createdParticiple: 'creada',
    updatedParticiple: 'actualizada',
    deletedParticiple: 'eliminada',
    activatedParticiple: 'activada',
    deactivatedParticiple: 'desactivada',
    viewLabel: 'Ver política',
    icon: FileCheck2,
  },
  agileRole: {
    resourceType: 'AgileRole',
    singular: 'Rol Agile',
    singularLower: 'Rol Agile',
    article: 'el',
    createdParticiple: 'creado',
    updatedParticiple: 'actualizado',
    deletedParticiple: 'eliminado',
    activatedParticiple: 'activado',
    deactivatedParticiple: 'desactivado',
    viewLabel: 'Ver Rol Agile',
    icon: Compass,
  },
  roleConfiguration: {
    resourceType: 'AgileStructureRoleConfiguration',
    singular: 'Configuración Agile',
    singularLower: 'configuración Agile',
    article: 'la',
    createdParticiple: 'creada',
    updatedParticiple: 'actualizada',
    deletedParticiple: 'eliminada',
    activatedParticiple: 'activada',
    deactivatedParticiple: 'desactivada',
    viewLabel: 'Ver configuración',
    icon: FolderKanban,
  },
  scheduledJob: {
    resourceType: 'ScheduledJob',
    singular: 'Tarea programada',
    singularLower: 'tarea programada',
    article: 'la',
    createdParticiple: 'creada',
    updatedParticiple: 'actualizada',
    deletedParticiple: 'eliminada',
    activatedParticiple: 'activada',
    deactivatedParticiple: 'desactivada',
    viewLabel: 'Ver tarea programada',
    icon: Clock,
  },
  sodRule: {
    resourceType: 'SoDRule',
    singular: 'Regla SoD',
    singularLower: 'regla SoD',
    article: 'la',
    createdParticiple: 'creada',
    updatedParticiple: 'actualizada',
    deletedParticiple: 'eliminada',
    activatedParticiple: 'activada',
    deactivatedParticiple: 'desactivada',
    viewLabel: 'Ver regla SoD',
    icon: Shield,
  },
  tribe: {
    resourceType: 'Tribe',
    singular: 'Tribe',
    singularLower: 'Tribe',
    article: 'la',
    createdParticiple: 'creada',
    updatedParticiple: 'actualizada',
    deletedParticiple: 'eliminada',
    activatedParticiple: 'activada',
    deactivatedParticiple: 'desactivada',
    viewLabel: 'Ver Tribe',
    icon: Compass,
  },
  squad: {
    resourceType: 'Squad',
    singular: 'Squad',
    singularLower: 'Squad',
    article: 'el',
    createdParticiple: 'creado',
    updatedParticiple: 'actualizado',
    deletedParticiple: 'eliminado',
    activatedParticiple: 'activado',
    deactivatedParticiple: 'desactivado',
    viewLabel: 'Ver Squad',
    icon: Compass,
  },
  chapter: {
    resourceType: 'Chapter',
    singular: 'Chapter',
    singularLower: 'Chapter',
    article: 'el',
    createdParticiple: 'creado',
    updatedParticiple: 'actualizado',
    deletedParticiple: 'eliminado',
    activatedParticiple: 'activado',
    deactivatedParticiple: 'desactivado',
    viewLabel: 'Ver Chapter',
    icon: Compass,
  },
  guild: {
    resourceType: 'Guild',
    singular: 'Guild',
    singularLower: 'Guild',
    article: 'el',
    createdParticiple: 'creado',
    updatedParticiple: 'actualizado',
    deletedParticiple: 'eliminado',
    activatedParticiple: 'activado',
    deactivatedParticiple: 'desactivado',
    viewLabel: 'Ver Guild',
    icon: Compass,
  },
};

export function operationToastTitles(
  kind: EntityListNavigationKind,
  action: TrackedEntityAction,
) {
  const meta = ENTITY_OPERATION_TOAST_META[kind];
  const entityLower = meta.singularLower;
  const actionNoun = action === 'create'
    ? 'Alta'
    : action === 'delete'
      ? 'Baja'
      : action === 'activate'
        ? 'Activación'
        : action === 'deactivate'
          ? 'Desactivación'
          : 'Cambio';

  const loading = action === 'create'
    ? `Creando ${entityLower}…`
    : action === 'delete'
      ? `Eliminando ${entityLower}…`
      : action === 'activate'
        ? `Activando ${entityLower}…`
        : action === 'deactivate'
          ? `Desactivando ${entityLower}…`
          : `Actualizando ${entityLower}…`;

  const success = action === 'create'
    ? `${meta.singular} ${meta.createdParticiple}`
    : action === 'delete'
      ? `${meta.singular} ${meta.deletedParticiple}`
      : action === 'activate'
        ? `${meta.singular} ${meta.activatedParticiple}`
        : action === 'deactivate'
          ? `${meta.singular} ${meta.deactivatedParticiple}`
          : `${meta.singular} ${meta.updatedParticiple}`;

  const failedVerb = action === 'create'
    ? 'crear'
    : action === 'delete'
      ? 'eliminar'
      : action === 'activate'
        ? 'activar'
        : action === 'deactivate'
          ? 'desactivar'
          : 'actualizar';

  return {
    loading,
    success,
    waitingApproval: `${actionNoun} pendiente de aprobación`,
    waitingManual: `${actionNoun} pendiente de envío manual`,
    scheduled: `${actionNoun} programada`,
    blocked: `Envío al Worker bloqueado`,
    failed: `No se pudo ${failedVerb} ${meta.article} ${entityLower}`,
    rejected: `${actionNoun} rechazada`,
    cancelled: `${actionNoun} cancelada`,
  };
}

/**
 * Registro compartido para deduplicar toasts entre el tracker directo de operaciones
 * iniciadas en esta pestaña y `useOperationNotificationFeedback`.
 */
const trackedTaskIds = new Map<string, number>();
const TRACKED_TASK_TTL_MS = 10 * 60_000;

function pruneTrackedTaskIds() {
  const now = Date.now();
  for (const [taskId, expiresAt] of trackedTaskIds) {
    if (expiresAt <= now) trackedTaskIds.delete(taskId);
  }
}

export function markTrackedOperationToastTaskId(taskId: string | null | undefined) {
  if (!taskId) return;
  pruneTrackedTaskIds();
  trackedTaskIds.set(taskId, Date.now() + TRACKED_TASK_TTL_MS);
}

export function isTrackedOperationToastTaskId(taskId: string | null | undefined): boolean {
  if (!taskId) return false;
  pruneTrackedTaskIds();
  return trackedTaskIds.has(taskId);
}

export function clearTrackedOperationToastTaskIds() {
  trackedTaskIds.clear();
}
