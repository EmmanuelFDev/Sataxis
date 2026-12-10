import { type AnyRecord } from '../../../utils/display';
import type { TechnicalPermissionDraft } from './businessApplicationTypes';
import { connectorKind, joinList, permissionPlatformKind, splitList, valueOf } from './businessApplicationRecords';
import { defaultTechnicalAccessResourceType, isTechnicalAccessResourceType } from '../../../shared/constants/technicalAccessResourceTypes';

export function parsePermissionSpec(permission?: AnyRecord, connector?: AnyRecord | null): TechnicalPermissionDraft {
  const resource = permission?.resource as AnyRecord | undefined;
  const effectiveGrantGovernancePolicy = permission?.effectiveGrantGovernancePolicy as AnyRecord | undefined;
  const effectiveRevokeGovernancePolicy = permission?.effectiveRevokeGovernancePolicy as AnyRecord | undefined;
  const action = valueOf(permission, 'action') || defaultActionForConnector(connector);
  const objectPath = valueOf(resource, 'resourcePath') || valueOf(permission, 'objectPath');
  const external = valueOf(resource, 'externalReference') || valueOf(permission, 'externalReference');
  const remediationKey = valueOf(permission, 'remediationKey');
  const connectorId = String(permission?.connectorId ?? connector?.id ?? '');
  const kind = permissionPlatformKind(action, objectPath, connector);
  const groups = objectPath.startsWith('AD:GROUPS:') ? objectPath.replace('AD:GROUPS:', '').replace(/\|/g, '; ') : external || remediationKey;
  const rawSqlParts = objectPath.startsWith('SQL:') ? objectPath.replace('SQL:', '').split('|') : [];
  const sqlV2 = rawSqlParts[0]?.toLowerCase() === 'v2';
  const sqlOffset = sqlV2 ? 2 : 0;
  const sqlMode = action === 'SqlDatabaseRole' ? 'Membresía de rol de base'
    : action === 'SqlObjectGrant' ? 'GRANT / REVOKE sobre objeto'
    : action === 'SqlCustomCommand' ? 'SQL personalizado'
    : sqlV2 ? rawSqlParts[1] || 'Tabla de permisos (INSERT / DELETE / SELECT)' : 'Tabla de permisos (INSERT / DELETE / SELECT)';
  const sqlParts = sqlV2 ? rawSqlParts.slice(sqlOffset) : rawSqlParts;
  const sqlObject = /^\[((?:[^\]]|\]\])*)\]\.\[((?:[^\]]|\]\])*)\]$/.exec(external);
  const sapParts = objectPath.startsWith('SAP:') ? objectPath.replace('SAP:', '').split('|') : [];
  const as400Parts = objectPath.startsWith('AS400:') ? objectPath.replace('AS400:', '').split('|') : [];
  return {
    reason: '',
    id: permission?.id ? String(permission.id) : undefined,
    technicalAccessResourceId: permission?.technicalAccessResourceId ? String(permission.technicalAccessResourceId) : null,
    resourceCode: valueOf(resource, 'code') || (permission ? `RES-${valueOf(permission, 'code')}`.slice(0, 64) : ''),
    resourceName: valueOf(resource, 'name') || valueOf(permission, 'name'),
    resourceType: valueOf(resource, 'resourceType') || defaultTechnicalAccessResourceType(action),
    rowVersion: permission ? valueOf(permission, 'rowVersion') || undefined : undefined,
    code: valueOf(permission, 'code'),
    name: valueOf(permission, 'name'),
    connectorId,
    accessMechanismId: valueOf(permission, 'accessMechanismId') || null,
    description: valueOf(permission, 'description'),
    criticality: valueOf(permission, 'criticality') || 'Medium',
    status: valueOf(permission, 'status') || 'Active',
    effectiveGrantPolicyName: valueOf(effectiveGrantGovernancePolicy, 'effectivePolicyName') || (permission ? 'Sin política aplicable' : 'Se resolverá al guardar el permiso'),
    grantPolicyRequiresJustification: Boolean(effectiveGrantGovernancePolicy?.requiresJustification ?? false),
    grantPolicyRequiredApprovalCount: Number(effectiveGrantGovernancePolicy?.requiredApprovalCount ?? 0),
    grantPolicyRequiresEvidence: Boolean(effectiveGrantGovernancePolicy?.requiresEvidence ?? false),
    effectiveRevokePolicyName: valueOf(effectiveRevokeGovernancePolicy, 'effectivePolicyName') || (permission ? 'Sin política aplicable' : 'Se resolverá al guardar el permiso'),
    revokePolicyRequiresJustification: Boolean(effectiveRevokeGovernancePolicy?.requiresJustification ?? false),
    revokePolicyRequiredApprovalCount: Number(effectiveRevokeGovernancePolicy?.requiredApprovalCount ?? 0),
    revokePolicyRequiresEvidence: Boolean(effectiveRevokeGovernancePolicy?.requiresEvidence ?? false),
    supportsAutomaticProvisioning: Boolean(permission?.supportsAutomaticProvisioning ?? true),
    supportsAutomaticRemoval: Boolean(permission?.supportsAutomaticRemoval ?? true),
    platformKind: kind,
    actionType: action,
    adGroups: groups,
    sqlProvisioningMode: sqlMode,
    sqlDatabase: valueOf(resource, 'externalScope') || sqlParts[0] || '',
    sqlSchema: sqlObject?.[1].replace(/\]\]/g, ']') || sqlParts[1] || 'dbo',
    sqlTable: sqlObject?.[2].replace(/\]\]/g, ']') || sqlParts[2] || '',
    sqlUserColumn: sqlParts[3] || 'UserName',
    sqlRoleColumn: sqlParts[4] || 'RoleCode',
    sqlApplicationColumn: sqlV2 ? (sqlParts[5] ?? '') : (sqlParts[5] || 'ApplicationCode'),
    sqlStatusColumn: sqlV2 ? (sqlParts[6] ?? '') : (sqlParts[6] || 'Status'),
    sqlRoleValue: sqlParts[7] || remediationKey.replace(/^SQL:/i, '') || external,
    sqlRevokePolicy: sqlParts[8] || 'Baja lógica por estado',
    sqlPermissionVerb: valueOf(permission, 'accessRight') || sqlParts[9] || 'SELECT',
    grantCommandTemplate: '',
    revokeCommandTemplate: '',
    verificationCommandTemplate: '',
    queryCommandTemplate: '',
    rollbackCommandTemplate: '',
    sapElementType: sapParts[0] || 'Rol simple',
    sapElementName: remediationKey.replace(/^SAP:/i, '') || sapParts[1] || external,
    sapFunction: sapParts[2] || 'BAPI_USER_ACTGROUPS_ASSIGN',
    as400Library: as400Parts[0] || '',
    as400Object: as400Parts[1] || '',
    as400ObjectType: as400Parts[2] || '*FILE',
    as400Authority: remediationKey.replace(/^AS400:/i, '') || as400Parts[3] || '*USE',
    as400Action: as400Parts[4] || 'Autoridad sobre objeto',
    roleIds: ((permission?.technicalRoleIds ?? []) as unknown[])
      .map(value => String(value))
      .filter(Boolean)
  };
}

export function defaultActionForConnector(connector?: AnyRecord | null) {
  const kind = connectorKind(connector);
  if (kind === 'Active Directory') return 'AdGroupMembership';
  if (kind === 'SQL Server') return 'SqlDatabaseRole';
  if (kind === 'SAP') return 'SapRoleProfile';
  if (kind === 'AS/400') return 'IbmIObjectAuthority';
  return 'PlatformPermission';
}

export function payloadFromPermissionDraft(draft: TechnicalPermissionDraft, app: AnyRecord, connector?: AnyRecord) {
  const technicalPlatformId = connector?.technicalPlatformId ?? null;
  const connectorId = draft.connectorId || null;
  const businessApplicationId = app?.id;
  let action = draft.actionType;
  let objectPath = '';
  let externalReference = '';
  let externalReferenceType = 'PermissionCode';
  let externalScope = '';
  let remediationKey = '';
  let description = draft.description.trim();

  if (draft.platformKind === 'Active Directory') {
    const groups = splitList(draft.adGroups);
    const first = groups[0] ?? draft.code.trim();
    action = 'AdGroupMembership';
    objectPath = '';
    externalReferenceType = 'SamAccountName';
    externalScope = '';
    externalReference = first;
    remediationKey = first;
    description ||= `Administra membresía en grupo de seguridad ${joinList(groups)}.`;
  } else if (draft.platformKind === 'SQL Server') {
    const mode = draft.sqlProvisioningMode || 'Tabla de permisos (INSERT / DELETE / SELECT)';
    action = mode === 'Membresía de rol de base'
      ? 'SqlDatabaseRole'
      : mode === 'GRANT / REVOKE sobre objeto'
        ? 'SqlObjectGrant'
        : mode === 'SQL personalizado'
          ? 'SqlCustomCommand'
          : 'SqlEntitlementTable';
    objectPath = '';
    externalReference = mode === 'GRANT / REVOKE sobre objeto'
      ? `[${(draft.sqlSchema.trim() || 'dbo').replace(/\]/g, ']]')}].[${draft.sqlTable.trim().replace(/\]/g, ']]')}]`
      : draft.sqlRoleValue.trim();
    if (mode === 'GRANT / REVOKE sobre objeto') objectPath = externalReference;
    if (mode === 'Membresía de rol de base') objectPath = '';
    externalReferenceType = action;
    externalScope = ''; // La base pertenece a la Conexión.
    remediationKey = `SQL:${externalReference}`;
    description ||= mode === 'Tabla de permisos (INSERT / DELETE / SELECT)'
      ? `Administra el permiso ${draft.sqlRoleValue} con la tabla configurada en el Conector.`
      : mode === 'Membresía de rol de base'
        ? `Administra la membresía del rol de base ${draft.sqlRoleValue}.`
        : mode === 'GRANT / REVOKE sobre objeto'
          ? `Administra ${draft.sqlPermissionVerb} sobre ${draft.sqlSchema || 'dbo'}.${draft.sqlTable} mediante GRANT, REVOKE y lectura de sys.database_permissions.`
          : 'Ejecuta plantillas SQL personalizadas de alta, baja y control definidas por el cliente.';
  } else if (draft.platformKind === 'SAP') {
    action = 'SapRoleProfile';
    objectPath = `SAP:${draft.sapElementType}|${draft.sapElementName.trim()}|${draft.sapFunction}`;
    externalReference = draft.sapElementName.trim();
    externalReferenceType = 'SapElementName';
    externalScope = draft.sapElementType;
    remediationKey = `SAP:${draft.sapElementName.trim()}`;
    description ||= `Administra ${draft.sapElementType.toLowerCase()} ${draft.sapElementName} en SAP.`;
  } else if (draft.platformKind === 'AS/400') {
    action = draft.as400Action === 'Grupo suplementario' ? 'IbmIGroupMembership' : draft.as400Action === 'Lista de autorización' ? 'IbmIAuthorizationList' : 'IbmIObjectAuthority';
    objectPath = `AS400:${draft.as400Library.trim()}|${draft.as400Object.trim()}|${draft.as400ObjectType}|${draft.as400Authority}|${draft.as400Action}`;
    externalReference = action === 'IbmIObjectAuthority' ? `${draft.as400Library}/${draft.as400Object} ${draft.as400Authority}` : draft.as400Object.trim();
    externalReferenceType = action;
    externalScope = action === 'IbmIObjectAuthority' ? draft.as400Library.trim() : '';
    remediationKey = `AS400:${draft.as400Authority}`;
    description ||= `Administra autoridad ${draft.as400Authority} sobre ${draft.as400Library}/${draft.as400Object}.`;
  } else {
    action = 'PlatformPermission';
    objectPath = draft.code.trim();
    externalReference = draft.code.trim();
    externalReferenceType = 'PermissionCode';
    remediationKey = draft.code.trim();
  }

  return {
    code: draft.code.trim(),
    name: draft.name.trim(),
    type: 'TechnicalPermission',
    technicalPlatformId,
    businessApplicationId,
    connectorId,
    accessMechanismId: draft.accessMechanismId || null,
    action,
    accessRight: action === 'SqlObjectGrant' ? draft.sqlPermissionVerb.toUpperCase() : '',
    resourceType: draft.platformKind === 'Active Directory'
      ? defaultTechnicalAccessResourceType(action)
      : isTechnicalAccessResourceType(draft.resourceType) ? draft.resourceType : defaultTechnicalAccessResourceType(action),
    objectPath,
    externalReference,
    externalReferenceType,
    externalScope,
    remediationKey,
    supportsAutomaticProvisioning: draft.supportsAutomaticProvisioning,
    supportsAutomaticRemoval: draft.supportsAutomaticRemoval,
    description,
    criticality: draft.criticality,
    status: draft.status
  };
}
