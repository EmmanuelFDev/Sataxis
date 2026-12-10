import type { FunctionalAccessFormValues } from './functionalAccessFormValues';
import { defaultTechnicalAccessResourceType, isTechnicalAccessResourceType } from '@/shared/constants/technicalAccessResourceTypes';

function activeDirectoryGroupReference(value: string) {
  return value.replace(/^AD:GROUPS:/i, '').replace(/^AD:/i, '').trim();
}

export function buildTechnicalRoleDefinition(values: FunctionalAccessFormValues, rowVersion: string) {
  const { technicalRoleDraft, technicalRolePermissions } = values;
  const physicalRole = technicalRoleDraft.materializationMode === 'PlatformEntitlement';
  if (
    !technicalRoleDraft.code.trim() ||
    !technicalRoleDraft.name.trim()
  )
    throw new Error('Código y nombre son obligatorios.');
  if (physicalRole && (!technicalRoleDraft.businessApplicationId || !technicalRoleDraft.connectorId))
    throw new Error('Aplicación y Conector son obligatorios para un Rol Técnico físico.');
  const activeDirectory = technicalRoleDraft.action === 'AdGroupMembership';
  const sql = technicalRoleDraft.action.startsWith('Sql');
  if (physicalRole && !technicalRoleDraft.action) throw new Error('Seleccioná el tipo de acceso del Rol Técnico físico.');
  const reference = activeDirectoryGroupReference(technicalRoleDraft.resource.externalReference);
  if (physicalRole && activeDirectory && !reference)
    throw new Error('Para un Rol Técnico físico de Active Directory indicá el sAMAccountName exacto del grupo.');
  if (
    physicalRole &&
    !activeDirectory &&
    !sql &&
    !isTechnicalAccessResourceType(technicalRoleDraft.resource.resourceType)
  )
    throw new Error('Seleccioná un tipo de recurso admitido para el Rol Técnico físico.');
  const resource = !physicalRole
    ? null
    : activeDirectory
      ? {
          ...technicalRoleDraft.resource,
          resourceType: defaultTechnicalAccessResourceType('AdGroupMembership'),
          externalReference: reference,
          externalReferenceType: 'SamAccountName',
          externalScope: '',
        }
      : technicalRoleDraft.resource;
  const resourcePayload = resource
    ? {
        code: resource.code.trim(),
        resourceType: resource.resourceType,
        externalReference: resource.externalReference?.trim() || null,
        externalReferenceType: resource.externalReferenceType?.trim() || null,
        externalScope: resource.externalScope?.trim() || null,
        resourcePath: resource.resourcePath?.trim() || null,
      }
    : null;
  return {
    code: technicalRoleDraft.code.trim(),
    name: technicalRoleDraft.name.trim(),
    businessApplicationId: physicalRole ? technicalRoleDraft.businessApplicationId : null,
    connectorId: physicalRole ? technicalRoleDraft.connectorId : null,
    description: technicalRoleDraft.description.trim(),
    criticality: technicalRoleDraft.criticality,
    status: technicalRoleDraft.status,
    reason: technicalRoleDraft.reason,
    materializationMode: technicalRoleDraft.materializationMode,
    action: physicalRole ? technicalRoleDraft.action : '',
    accessRight: physicalRole && technicalRoleDraft.action === 'SqlObjectGrant' ? technicalRoleDraft.accessRight || 'SELECT' : '',
    accessMechanismId: physicalRole ? technicalRoleDraft.accessMechanismId || null : null,
    defaultTargetScope: physicalRole ? technicalRoleDraft.defaultTargetScope : undefined,
    technicalAccessResourceId: physicalRole ? technicalRoleDraft.technicalAccessResourceId : null,
    resource: resourcePayload,
    operations: physicalRole ? technicalRoleDraft.operations : [],
    technicalPermissionIds: technicalRolePermissions.map((item) => item.id),
    roleRelations: technicalRoleDraft.roleRelations.map((relation) => ({
      contributingTechnicalRoleId: relation.contributingTechnicalRoleId,
    })),
    rowVersion: rowVersion || null,
  };
}

export function buildTechnicalPermissionDefinition(values: FunctionalAccessFormValues, rowVersion: string) {
  const { technicalPermissionDraft } = values;
  const activeDirectory = technicalPermissionDraft.action === 'AdGroupMembership';
  const sql = technicalPermissionDraft.action.startsWith('Sql');
  if (
    !technicalPermissionDraft.code.trim() ||
    !technicalPermissionDraft.name.trim() ||
    !technicalPermissionDraft.businessApplicationId ||
    !technicalPermissionDraft.connectorId ||
    !technicalPermissionDraft.action.trim()
  )
    throw new Error('Código, nombre, aplicación, conector y tipo de acceso son obligatorios.');
  const reference = activeDirectoryGroupReference(technicalPermissionDraft.resource.externalReference);
  if (activeDirectory && !reference)
    throw new Error('Para Active Directory indicá el sAMAccountName exacto del grupo.');
  if (!activeDirectory && !sql && !isTechnicalAccessResourceType(technicalPermissionDraft.resource.resourceType))
    throw new Error('Seleccioná un tipo de recurso admitido.');
  const resource = activeDirectory
    ? {
        ...technicalPermissionDraft.resource,
        resourceType: defaultTechnicalAccessResourceType(technicalPermissionDraft.action),
        externalReference: reference,
        externalReferenceType: 'SamAccountName',
        externalScope: '',
      }
    : technicalPermissionDraft.resource;
  const resourcePayload = {
    code: resource.code.trim(),
    resourceType: resource.resourceType,
    externalReference: resource.externalReference?.trim() || null,
    externalReferenceType: resource.externalReferenceType?.trim() || null,
    externalScope: resource.externalScope?.trim() || null,
    resourcePath: resource.resourcePath?.trim() || null,
  };
  return {
    code: technicalPermissionDraft.code.trim(),
    name: technicalPermissionDraft.name.trim(),
    businessApplicationId: technicalPermissionDraft.businessApplicationId,
    connectorId: technicalPermissionDraft.connectorId,
    technicalAccessResourceId: technicalPermissionDraft.technicalAccessResourceId,
    resource: resourcePayload,
    action: technicalPermissionDraft.action.trim(),
    accessMechanismId: technicalPermissionDraft.accessMechanismId || null,
    accessRight:
      technicalPermissionDraft.action === 'SqlObjectGrant'
        ? technicalPermissionDraft.accessRight || 'SELECT'
        : '',
    description: technicalPermissionDraft.description.trim(),
    criticality: technicalPermissionDraft.criticality,
    status: technicalPermissionDraft.status,
    reason: technicalPermissionDraft.reason,
    operations: technicalPermissionDraft.operations,
    rowVersion: rowVersion || null,
  };
}

export type TechnicalRoleDefinition = ReturnType<typeof buildTechnicalRoleDefinition>;
export type TechnicalPermissionDefinition = ReturnType<typeof buildTechnicalPermissionDefinition>;
