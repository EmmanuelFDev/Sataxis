import { modelEntityTypeLabel } from '@/shared/domain/modelEntityTypePresentation';

export const ACTION_GOVERNANCE_OPERATION_LABELS = {
  AcceptRisk: "Aceptar riesgo",
  Activate: "Activar",
  ActivateStructureRole: "Activar configuración en estructura",
  AddAdditionalLaborRole: "Agregar Rol Laboral adicional",
  AddContextualLaborRole: "Agregar Rol Laboral en Posición",
  AddLaborRole: "Agregar Rol Laboral",
  AddPosition: "Agregar Posición",
  Apply: "Aplicar cambios",
  ApplyAgileRoleModel: "Aplicar cambio de Rol Agile",
  ApplyAgileStructureModel: "Aplicar cambio de Estructura Agile",
  ApplyLaborRoleModel: "Aplicar cambio de Rol Laboral",
  ApplyPermissionModel: "Aplicar cambio de Permiso Técnico",
  ApplyPositionModel: "Aplicar modelo de Posición Laboral",
  ApplyRoleModel: "Aplicar cambio de Rol Técnico",
  AssignAgileRoleInChapter: "Asignar Identidad en Chapter",
  AssignAgileRoleInGuild: "Asignar Identidad en Guild",
  AssignAgileRoleInSquad: "Asignar Identidad en Squad",
  AssignAgileRoleInTribe: "Asignar Identidad en Tribe",
  AssignIdentity: "Asignar Identidad",
  AssignOrganizationalPosition: "Asignar Unidad/Posición",
  AssignPersonAgileRole: "Asignar Rol Agile",
  AssignRelation: "Asignar relación",
  AssignStructureRole: "Agregar configuración en estructura",
  CancelOrganizationalSchedule: "Cancelar programación de Unidad/Posición",
  CancelSchedule: "Cancelar programación",
  ChangeTechnicalComposition: "Modificar composición técnica",
  Create: "Crear",
  Deactivate: "Desactivar",
  DeactivateStructureRole: "Desactivar configuración en estructura",
  Delete: "Eliminar",
  ExecuteAccessRemediation: "Ejecutar cambio gobernado",
  Expire: "Aplicar vencimiento",
  ExtendAgileAssignment: "Ampliar vigencia de asignación Agile",
  ExtendAgileAssignmentInChapter: "Ampliar vigencia de asignación Agile en Chapter",
  ExtendAgileAssignmentInGuild: "Ampliar vigencia de asignación Agile en Guild",
  ExtendAgileAssignmentInSquad: "Ampliar vigencia de asignación Agile en Squad",
  ExtendAgileAssignmentInTribe: "Ampliar vigencia de asignación Agile en Tribe",
  ExtendValidity: "Prorrogar vigencia",
  Grant: "Asignar acceso",
  ImportCatalog: "Importar catálogo",
  Insert: "Crear",
  MarkFalsePositive: "Marcar como falso positivo",
  Move: "Mover",
  MoveOrganizationalPosition: "Trasladar Unidad/Posición",
  ObserveAccessRemediation: "Consultar estado de acceso",
  PauseSchedule: "Pausar programación",
  PublishVersion: "Publicar versión",
  Query: "Consultar",
  Reconcile: "Conciliar",
  ReconcileAccessModel: "Conciliar modelo de accesos",
  ReconcilePersonAccessModel: "Conciliar accesos de Identidad",
  RemoveAdditionalLaborRole: "Quitar Rol Laboral adicional",
  RemoveAgileAssignmentInChapter: "Retirar asignación de Identidad de Chapter",
  RemoveAgileAssignmentInGuild: "Retirar asignación de Identidad de Guild",
  RemoveAgileAssignmentInSquad: "Retirar asignación de Identidad de Squad",
  RemoveAgileAssignmentInTribe: "Retirar asignación de Identidad de Tribe",
  RemoveContextualLaborRole: "Quitar Rol Laboral de Posición",
  RemoveIdentityAssignment: "Retirar asignación de Identidad",
  RemoveLaborRole: "Quitar Rol Laboral",
  RemoveOrganizationalAssignment: "Retirar asignación de Unidad/Posición",
  RemovePersonAgileRole: "Retirar Rol Agile",
  RemovePosition: "Quitar Posición",
  RemoveRelation: "Retirar relación",
  RemoveStructureRole: "Quitar configuración de estructura",
  ResumeSchedule: "Reanudar programación",
  Revoke: "Revocar acceso",
  Rollback: "Revertir",
  RotateCredentials: "Cambiar credenciales",
  RunManually: "Ejecución manual",
  Schedule: "Programar",
  SynchronizeAccess: "Sincronizar accesos",
  Update: "Actualizar",
  UpdateAttributes: "Modificar atributos",
  UpdateConnectors: "Modificar Conectores",
  UpdateExternalIdentifier: "Modificar identificador externo en Conector",
  UpdateMainAccount: "Modificar Cuenta principal",
  UpdateOwnership: "Modificar titularidad",
  UpdatePrimaryOrganizationalPosition: "Modificar Unidad/Posición principal",
  UpdateStructureRoleValidity: "Modificar vigencia de configuración",
  UpdateSystemAssignments: "Modificar Grupos y Roles directos",
  UpdateSystemPermissions: "Modificar permisos del Sistema",
  UpdateSystemRoles: "Modificar Roles del Sistema",
  UpdateSystemGroups: "Modificar Grupos del Sistema",
  Verify: "Verificar",
} as const;

export type ActionGovernanceOperationType = keyof typeof ACTION_GOVERNANCE_OPERATION_LABELS;

type ActionGovernanceOperationOverrides = Partial<Record<ActionGovernanceOperationType, string>>;

const ACTION_GOVERNANCE_ENTITY_OPERATION_LABELS: Record<
  string,
  ActionGovernanceOperationOverrides
> = {
  AccessDeviation: {
    Grant: "Asignar acceso",
    Revoke: "Revocar acceso",
  },
  AccessPolicyException: {
    Grant: "Crear excepción",
    Revoke: "Revocar excepción",
  },
  AgileChapter: {
    ActivateStructureRole: "Activar configuración de Rol Agile",
    AssignStructureRole: "Agregar Rol Agile",
    DeactivateStructureRole: "Desactivar configuración de Rol Agile",
    RemoveIdentityAssignment: "Retirar asignación de Identidad de Chapter",
    RemoveStructureRole: "Quitar Rol Agile",
    UpdateStructureRoleValidity: "Modificar vigencia de configuración de Rol Agile",
  },
  AgileGuild: {
    ActivateStructureRole: "Activar configuración de Rol Agile",
    AssignStructureRole: "Agregar Rol Agile",
    DeactivateStructureRole: "Desactivar configuración de Rol Agile",
    RemoveIdentityAssignment: "Retirar asignación de Identidad de Guild",
    RemoveStructureRole: "Quitar Rol Agile",
    UpdateStructureRoleValidity: "Modificar vigencia de configuración de Rol Agile",
  },
  AgileSquad: {
    ActivateStructureRole: "Activar configuración de Rol Agile",
    AssignStructureRole: "Agregar Rol Agile",
    DeactivateStructureRole: "Desactivar configuración de Rol Agile",
    RemoveIdentityAssignment: "Retirar asignación de Identidad de Squad",
    RemoveStructureRole: "Quitar Rol Agile",
    UpdateStructureRoleValidity: "Modificar vigencia de configuración de Rol Agile",
  },
  AgileTribe: {
    ActivateStructureRole: "Activar configuración de Rol Agile",
    AssignStructureRole: "Agregar Rol Agile",
    DeactivateStructureRole: "Desactivar configuración de Rol Agile",
    RemoveIdentityAssignment: "Retirar asignación de Identidad de Tribe",
    RemoveStructureRole: "Quitar Rol Agile",
    UpdateStructureRoleValidity: "Modificar vigencia de configuración de Rol Agile",
  },
  BusinessApplicationConnector: {
    AssignRelation: "Vincular Conector",
    Delete: "Eliminar vínculo",
  },
  Person: {
    AssignAgileRoleInChapter: "Asignar Rol Agile en Chapter",
    AssignAgileRoleInGuild: "Asignar Rol Agile en Guild",
    AssignAgileRoleInSquad: "Asignar Rol Agile en Squad",
    AssignAgileRoleInTribe: "Asignar Rol Agile en Tribe",
  },
  PersonAdditionalLaborRoleAssignment: {
    AssignRelation: "Asignar Rol Laboral",
    Delete: "Retirar Rol Laboral",
  },
  PersonAgileRoleAssignment: {
    AssignRelation: "Asignar Rol Agile a la Identidad",
    RemoveRelation: "Retirar Rol Agile de la Identidad",
  },
  PersonOrganizationalAssignment: {
    AssignRelation: "Asignar Posición",
  },
  AgileStructureRoleConfiguration: {
    AssignRelation: "Asignar Rol Agile a la estructura",
    RemoveRelation: "Retirar Rol Agile de la estructura",
  },
  OrganizationUnitPosition: {
    UpdateAttributes: "Modificar Roles Laborales contextuales",
  },
};

export function isActionGovernanceOperationType(
  operationType: string,
): operationType is ActionGovernanceOperationType {
  return Object.prototype.hasOwnProperty.call(ACTION_GOVERNANCE_OPERATION_LABELS, operationType);
}

const HIDDEN_ACTION_POLICY_ENTITY_TYPES = new Set(["MatrixGroup", "MatrixTemplate", "SecurityMatrix", "MatrixImport", "SoDRule", "SoDViolation"]);

export function isVisibleActionGovernanceEntityType(entityType: string) {
  return !HIDDEN_ACTION_POLICY_ENTITY_TYPES.has(entityType);
}

export function actionGovernanceEntityTypes(items: readonly { entityType: string }[]) {
  return Array.from(new Set(
    items
      .filter(item => isVisibleActionGovernanceEntityType(item.entityType))
      .map(item => item.entityType),
  ));
}

export function actionGovernanceEntityLabel(entityType: string) {
  return modelEntityTypeLabel(entityType);
}

export function actionGovernanceOperationLabel(
  entityType: string,
  operationType: string,
  operationLabel?: string | null,
) {
  if (isActionGovernanceOperationType(operationType)) {
    const entityLabel = ACTION_GOVERNANCE_ENTITY_OPERATION_LABELS[entityType]?.[operationType];
    return entityLabel ?? ACTION_GOVERNANCE_OPERATION_LABELS[operationType];
  }

  const authoritativeLabel = operationLabel?.trim();
  if (authoritativeLabel) return authoritativeLabel;

  return operationType
    ? `Operación no reconocida (${operationType})`
    : "Sin operación registrada";
}
