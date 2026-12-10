import { requestTechnicalRoleModel } from '@/features/functional-access/technicalRoleModelApi';
import { useRef, useState } from 'react';
import { buildTechnicalRolePatch } from '../../functional-access/technicalRoleUpdate';
import { api } from '../../../services/api';
import { type AnyRecord } from '../../../utils/display';
import { emptyRoleOperations, emptyTechnicalAccessResource } from '../../functional-access/functionalAccessModel';
import type { TechnicalRoleRelationModel, TechnicalRoleResolutionPreview } from '../../functional-access/functionalAccessTypes';
import type { AppDetail } from '../components/BusinessApplicationDetailPanels';
import { governedWorkActiveOf, valueOf, type ActiveTab, type ConfirmState, type TechnicalRoleDraft } from '../domain/businessApplicationModel';
import type { ActionExecutionMode } from '../../access-approval-policy/domain/accessApprovalPolicyTypes';
import { defaultTechnicalAccessResourceType, isTechnicalAccessResourceType } from '../../../shared/constants/technicalAccessResourceTypes';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import {
  extractGovernedResultMetadata,
  useGovernedOperationToast,
} from '@/shared/governed-operations/GovernedOperationToastProvider';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { approvalPreviewConfirmation, catalogApprovalMessage, type ApprovalPreview } from '@/shared/governed-operations/approvalPreview';
import { technicalAccessChangeOperations, useTechnicalAccessReasonPolicies } from '@/features/functional-access/hooks/useTechnicalAccessReasonPolicies';
import { canToggleConfiguredStatus, isActiveConfiguredStatus } from '@/shared/status/configuredStatus';

interface ApplicationRolesOptions {
  detail: AppDetail | null;
  connectorMap: Map<string, AnyRecord>;
  deleteMode: ActionExecutionMode;
  setNotice: (notice: string) => void;
  setConfirm: (state: ConfirmState | null) => void;
  reloadDetail: (tab?: ActiveTab) => Promise<void>;
}

function activeDirectoryGroupReference(value: string) {
  return value.replace(/^AD:GROUPS:/i, '').replace(/^AD:/i, '').trim();
}

function buildRolePayload(detail: AppDetail, draft: TechnicalRoleDraft, connectorMap: Map<string, AnyRecord>) {
  if (draft.materializationMode !== 'PlatformEntitlement')
    throw new Error('Los contenedores lógicos se administran desde el catálogo de Roles Técnicos.');
  const appId = detail.application?.id;
  const connectorId = draft.connectorId || null;
  const connector = connectorId ? (connectorMap.get(connectorId) ?? [...connectorMap.values()].find(item => item.id === connectorId)) : undefined;
  const technicalPlatformId = draft.technicalPlatformId;
  if (!appId || !technicalPlatformId || !connectorId || !draft.code.trim() || !draft.name.trim()) {
    throw new Error('Código, nombre, Plataforma Técnica, Aplicación y conector son obligatorios.');
  }

  const physicalRole = draft.materializationMode === 'PlatformEntitlement';
  const activeDirectory = valueOf(connector, 'type') === 'ActiveDirectoryLdap';
  const sqlServer = valueOf(connector, 'type') === 'SqlServer';
  const reference = activeDirectoryGroupReference(draft.resource.externalReference);
  if (physicalRole && activeDirectory && !reference) {
    throw new Error('Para un Rol Técnico físico de Active Directory indicá el sAMAccountName exacto del grupo.');
  }
  if (physicalRole && sqlServer && !draft.resource.externalReference.trim()) {
    throw new Error('Indicá el nombre externo del rol o acceso SQL.');
  }
  if (physicalRole && !activeDirectory && !sqlServer && !isTechnicalAccessResourceType(draft.resource.resourceType)) {
    throw new Error('Seleccioná un tipo de recurso admitido para el Rol Técnico físico.');
  }

  const resource = !physicalRole ? null : activeDirectory ? {
    ...draft.resource,

    resourceType: defaultTechnicalAccessResourceType('AdGroupMembership'),
    externalReference: reference,
    externalReferenceType: 'SamAccountName',
    externalScope: '',
  } : draft.resource;
  const resourcePayload = resource ? {
    code: resource.code.trim(),

    resourceType: resource.resourceType,
    externalReference: resource.externalReference?.trim() || null,
    externalReferenceType: resource.externalReferenceType?.trim() || null,
    externalScope: resource.externalScope?.trim() || null,
    resourcePath: resource.resourcePath?.trim() || null,

  } : null;

  return {
    code: draft.code.trim(),
    name: draft.name.trim(),
    businessApplicationId: appId,
    connectorId,
    accessMechanismId: physicalRole ? draft.accessMechanismId || null : null,
    materializationMode: draft.materializationMode,
    defaultTargetScope: physicalRole ? draft.defaultTargetScope : undefined,
    technicalAccessResourceId: physicalRole ? draft.technicalAccessResourceId : null,
    resource: resourcePayload,
    description: draft.description.trim(),
    criticality: draft.criticality,
    status: draft.status,
    technicalPermissionIds: draft.permissionIds,
    roleRelations: draft.roleRelations.map(relation => ({
      contributingTechnicalRoleId: relation.contributingTechnicalRoleId,
    })),
    operations: physicalRole ? draft.operations : [],
    reason: draft.reason.trim() || null,
    rowVersion: draft.rowVersion ?? null,
  };
}

export function useApplicationTechnicalRoles({
  detail,
  connectorMap,
  deleteMode,
  setNotice,
  reloadDetail,
}: ApplicationRolesOptions) {
  const { notifyError } = useToastNotification();
  const { trackOperation } = useGovernedOperationToast();
  const resolveReasonPolicy = useTechnicalAccessReasonPolicies();
  const [technicalRoleDraft, setTechnicalRoleDraft] = useState<TechnicalRoleDraft | null>(null);
  const [technicalRolePreview, setTechnicalRolePreview] = useState<TechnicalRoleResolutionPreview | null>(null);
  const baseline = useRef<{ id: string; rowVersion: string; payload: ReturnType<typeof buildRolePayload> } | null>(null);

  function setRoleDraft(draft: TechnicalRoleDraft | null) {
    setTechnicalRoleDraft(draft);
    setTechnicalRolePreview(null);
  }

  function permissionsForRole(role: AnyRecord) {
    const technicalRoleId = String(role.id ?? '');
    const ids = new Set((detail?.technicalRolePermissions ?? []).filter(row => String(row.technicalRoleId ?? '') === technicalRoleId).map(row => String(row.technicalPermissionId ?? '')));
    return (detail?.technicalPermissions ?? []).filter(permission => ids.has(String(permission.id ?? '')));
  }

  function relationsForRole(role: AnyRecord): TechnicalRoleRelationModel[] {
    const technicalRoleId = String(role.id ?? '');
    return (detail?.technicalRoleCompositions ?? []).flatMap(row => {
      const receivingRoleId = String(row.receivingTechnicalRoleId ?? '');
      const contributingRoleId = String(row.contributingTechnicalRoleId ?? '');
      if (receivingRoleId === technicalRoleId && contributingRoleId) {
        return [{ contributingTechnicalRoleId: contributingRoleId }];
      }
      return [];
    });
  }

  function technicalRoleDraftFrom(role?: AnyRecord): TechnicalRoleDraft {
    const connectorId = String(role?.connectorId ?? '');
    const connector = connectorId ? (connectorMap.get(connectorId) ?? [...connectorMap.values()].find(item => String(item.id ?? '') === connectorId)) : undefined;
    const technicalPlatformId = role?.technicalPlatformId ? String(role.technicalPlatformId) : connector?.technicalPlatformId ? String(connector.technicalPlatformId) : null;
    const businessApplicationId = detail?.application?.id ? String(detail.application.id) : null;
    const materializationMode = !role || valueOf(role, 'materializationMode') === 'PlatformEntitlement' ? 'PlatformEntitlement' : 'LogicalContainer';
    const configuredScope = valueOf(role, 'defaultTargetScope');
    const defaultTargetScope = configuredScope === 'RoleOnly' || configuredScope === 'RoleAndContents' ? configuredScope : 'ContentsOnly';
    const selectedPermissionIds = role ? permissionsForRole(role).map(permission => String(permission.id ?? '')) : [];
    return {
      id: role?.id ? String(role.id) : undefined,
      rowVersion: valueOf(role, 'rowVersion') || undefined,
      code: valueOf(role, 'code'),
      name: valueOf(role, 'name'),
      connectorId,
      technicalPlatformId,
      businessApplicationId,
      materializationMode,
      defaultTargetScope,
      technicalAccessResourceId: role?.technicalAccessResourceId ? String(role.technicalAccessResourceId) : null,
      resource: emptyTechnicalAccessResource(),
      description: valueOf(role, 'description'),
      criticality: valueOf(role, 'criticality') || 'Medium',
      status: valueOf(role, 'status') || 'Active',
      permissionIds: selectedPermissionIds,
      roleRelations: role ? relationsForRole(role) : [],
      operations: materializationMode === 'PlatformEntitlement' ? emptyRoleOperations() : [],
      reason: '',
    };
  }

  async function openTechnicalRole(role: AnyRecord) {
    if (governedWorkActiveOf(detail?.application) || governedWorkActiveOf(role)) {
      setNotice('La Aplicación o el Rol Técnico tiene un cambio gobernado en curso.');
      return;
    }
    const id = role.id;
    try {
      const model = await requestTechnicalRoleModel(`/api/technicalaccessmodels/technicalroles/${id}`);
      if (!model.connectorId)
        throw new Error('El contenedor lógico se administra desde el catálogo de Roles Técnicos.');
      if (model.modelChangeTaskId) { setNotice('El Rol Técnico tiene una propuesta pendiente. Consultá la tarea desde su ficha en el catálogo técnico.'); return; }
      const includedRoles = model.includedRoles ?? model.includedTechnicalRoles ?? [];
      const roleRelations = model.roleRelations?.length
        ? model.roleRelations
        : includedRoles.map(item => ({ contributingTechnicalRoleId: item.id, role: item }));
      const draft: TechnicalRoleDraft = {
        id: model.id,
        rowVersion: model.rowVersion,
        code: model.code,
        name: model.name,
        connectorId: model.connectorId,
        accessMechanismId: model.accessMechanismId,
        technicalPlatformId: model.technicalPlatformId,
        businessApplicationId: model.businessApplicationId,
        materializationMode: model.materializationMode ?? 'LogicalContainer',
        defaultTargetScope: model.defaultTargetScope ?? 'ContentsOnly',
        technicalAccessResourceId: model.technicalAccessResourceId ?? null,
        resource: model.resource ?? emptyTechnicalAccessResource(),
        description: model.description,
        criticality: model.criticality,
        status: model.status,
        permissionIds: (model.technicalPermissions ?? []).map(permission => permission.id),
        roleRelations,
        operations: model.materializationMode === 'PlatformEntitlement'
          ? model.operations ?? emptyRoleOperations()
          : [],
        reason: '',
      };
      if (!detail) throw new Error('No se pudo cargar la Aplicación del Rol Técnico.');
      baseline.current = { id: model.id, rowVersion: model.rowVersion, payload: structuredClone(buildRolePayload(detail, draft, connectorMap)) };
      setRoleDraft(draft);
    } catch (error) {
      setNotice(error instanceof Error ? error.message : 'No se pudo cargar el modelo completo del Rol Técnico.');
    }
  }

  async function previewRole(operationType: TechnicalRoleResolutionPreview['operationType']) {
    if (!detail || !technicalRoleDraft) return;
    const current = detail.technicalRoles.find(role => String(role.id ?? '') === technicalRoleDraft.id);
    if (governedWorkActiveOf(detail.application) || governedWorkActiveOf(current)) {
      setNotice('La Aplicación o el Rol Técnico tiene un cambio gobernado en curso.');
      return;
    }
    try {
      const payload = buildRolePayload(detail, technicalRoleDraft, connectorMap);
      const path = technicalRoleDraft.id
        ? `/api/technicalaccessmodels/technicalroles/${technicalRoleDraft.id}/preview`
        : '/api/technicalaccessmodels/technicalroles/preview';
      const preview = await api.raw<TechnicalRoleResolutionPreview>(`${path}?operation=${operationType}`, { method: 'POST', body: JSON.stringify(payload) });
      setTechnicalRolePreview(preview);
      setNotice(`Vista previa ${operationType}: ${preview.physicalTargets.length} objetivos físicos y ${preview.effectiveCapabilities.length} capacidades efectivas.`);
    } catch (error) {
      setTechnicalRolePreview(null);
      setNotice(error instanceof Error ? error.message : 'No se pudo resolver la vista previa del Rol Técnico.');
    }
  }

  async function saveRole() {
    if (!detail || !technicalRoleDraft) return;
    const current = detail.technicalRoles.find(role => String(role.id ?? '') === technicalRoleDraft.id);
    if (governedWorkActiveOf(detail.application) || governedWorkActiveOf(current)) {
      setNotice('La Aplicación o el Rol Técnico tiene un cambio gobernado en curso.');
      return;
    }
    try {
      const payload = buildRolePayload(detail, technicalRoleDraft, connectorMap);
      if (technicalRoleDraft.id) {
        const original = baseline.current;
        if (!original || original.id !== technicalRoleDraft.id) throw new Error('Falta la versión original. Volvé a abrir el Rol Técnico.');
        const patch = buildTechnicalRolePatch(original.payload, payload, original.rowVersion, null);
        if (!patch) { setNotice('No hay cambios para guardar.'); return; }
        const policy = resolveReasonPolicy('technicalRole', technicalAccessChangeOperations('technicalRole', patch.changes, payload.status));
        if (!policy) return;
        const message = '¿Querés guardar el Rol Técnico?';
        const preview = policy.requiredByApproval ? await api.post<ApprovalPreview>(
          `/api/technicalaccessmodels/technicalroles/${technicalRoleDraft.id}/approval-preview`, patch, { query: true }) : null;
        const reason = await confirmOperationReason('edit', policy, technicalRoleDraft.reason,
          value => setTechnicalRoleDraft(current => current ? { ...current, reason: value } : current),
          { message, confirmLabel: 'Guardar', ...(preview ? approvalPreviewConfirmation(preview, message) : undefined) });
        if (reason === null) return;
        const saved = await requestTechnicalRoleModel(`/api/technicalaccessmodels/technicalroles/${technicalRoleDraft.id}`, {
          method: 'PATCH', body: JSON.stringify({ ...patch, operationReason: reason.trim() || null }),
        });
        const meta = extractGovernedResultMetadata(saved, String(technicalRoleDraft.id));
        trackOperation({
          kind: 'technicalRole',
          action: 'update',
          entityId: String(technicalRoleDraft.id),
          taskId: meta.taskId,
          initialStatus: meta.initialStatus,
          itemLabel: String(technicalRoleDraft.name || saved.name || '').trim(),
        });
      } else {
        const policy = resolveReasonPolicy('technicalRole', ['Create']);
        if (!policy) return;
        const message = '¿Querés crear el Rol Técnico?';
        const preview = policy.requiredByApproval ? await api.post<ApprovalPreview>(
          '/api/technicalaccessmodels/technicalroles/approval-preview', payload, { query: true }) : null;
        const reason = await confirmOperationReason('create', policy, technicalRoleDraft.reason,
          value => setTechnicalRoleDraft(current => current ? { ...current, reason: value } : current),
          { message, confirmLabel: 'Crear', ...(preview ? approvalPreviewConfirmation(preview, message) : undefined) });
        if (reason === null) return;
        const saved = await requestTechnicalRoleModel('/api/technicalaccessmodels/technicalroles', {
          method: 'POST', body: JSON.stringify({ ...payload, reason: reason.trim() || null }),
        });
        const meta = extractGovernedResultMetadata(saved);
        trackOperation({
          kind: 'technicalRole',
          action: 'create',
          entityId: String(saved.id ?? meta.entityId ?? ''),
          taskId: meta.taskId,
          initialStatus: meta.initialStatus,
          itemLabel: String(technicalRoleDraft.name || saved.name || '').trim(),
        });
      }
      setRoleDraft(null);
      setNotice('');
      await reloadDetail('technicalroles');
    } catch (error) {
      setNotice(error instanceof Error ? error.message : 'No se pudo guardar el Rol Técnico.');
    }
  }

  async function toggleRoleStatus(role: AnyRecord) {
    if (governedWorkActiveOf(detail?.application) || governedWorkActiveOf(role)) {
      notifyError('La Aplicación o el Rol Técnico tiene un cambio gobernado en curso.');
      return;
    }
    try {
      const model = await requestTechnicalRoleModel(`/api/technicalaccessmodels/technicalroles/${role.id}`);
      if (model.modelChangeTaskId) throw new Error('El Rol Técnico tiene un cambio gobernado en curso.');
      if (!canToggleConfiguredStatus(model.status)) throw new Error('El estado configurado del Rol Técnico no admite la acción rápida Activar/Desactivar.');
      const activate = !isActiveConfiguredStatus(model.status);
      const policy = resolveReasonPolicy('technicalRole', [activate ? 'Activate' : 'Deactivate']);
      if (!policy) return;
      const message = await catalogApprovalMessage(policy.requiredByApproval, 'TechnicalRole', model.id, activate ? 'Activate' : 'Deactivate',
        `¿Querés ${activate ? 'activar' : 'desactivar'} el Rol Técnico «${model.name}»?`, model.rowVersion);
      const reason = await confirmOperationReason('edit', policy, '', () => {}, {
        message,
        confirmLabel: activate ? 'Activar' : 'Desactivar', cancelLabel: 'Cancelar',
      });
      if (reason === null) return;
      const patch = buildTechnicalRolePatch(model, { ...model, status: activate ? 'Active' : 'Inactive' }, model.rowVersion,
        reason);
      if (!patch) return;
      const saved = await requestTechnicalRoleModel(`/api/technicalaccessmodels/technicalroles/${model.id}`, { method: 'PATCH', body: JSON.stringify(patch) });
      const meta = extractGovernedResultMetadata(saved, String(model.id));
      trackOperation({
        kind: 'technicalRole',
        action: activate ? 'activate' : 'deactivate',
        entityId: String(model.id),
        taskId: meta.taskId,
        initialStatus: meta.initialStatus,
        itemLabel: model.name,
      });
      setNotice('');
      await reloadDetail('technicalroles');
    } catch (error) {
      notifyError(error instanceof Error ? error.message : 'No se pudo cambiar el estado del Rol Técnico.');
    }
  }

  async function startDeleteRole(role: AnyRecord) {
    if (governedWorkActiveOf(detail?.application) || governedWorkActiveOf(role)) {
      notifyError('La Aplicación o el Rol Técnico ya tiene un cambio gobernado en curso.');
      return;
    }
    const governed = deleteMode === 'Governed';
    const policy = resolveReasonPolicy('technicalRole', ['Delete']);
    if (!policy) return;
    try {
      const id = String(role.id ?? '');
      if (!id) throw new Error('El Rol Técnico no tiene identificador válido.');
      const message = await catalogApprovalMessage(policy.requiredByApproval, 'TechnicalRole', id, 'Delete', governed
        ? `Se solicitará la eliminación lógica de ${valueOf(role, 'name', 'code')}. Seguirá vigente hasta que el Worker aplique la tarea.`
        : `Se eliminará lógicamente ${valueOf(role, 'name', 'code')}.`);
      const reason = await confirmOperationReason('edit', policy, '', () => {}, {
        title: 'Eliminar Rol Técnico', message, confirmLabel: 'Eliminar', cancelLabel: 'Cancelar',
      });
      if (reason === null) return;
      const result = await api.raw<unknown>(`/api/technicalroles/${id}`, {
        method: 'DELETE', body: JSON.stringify({ operationReason: reason.trim() || null }),
      });
      const meta = extractGovernedResultMetadata(result, id);
      trackOperation({
        kind: 'technicalRole',
        action: 'delete',
        entityId: id,
        taskId: meta.taskId,
        initialStatus: meta.initialStatus,
        itemLabel: valueOf(role, 'name', 'code'),
      });
      setNotice(''); await reloadDetail('technicalroles');
    } catch (error) { notifyError(error); }
  }

  return {
    technicalRoleDraft,
    technicalRolePreview,
    setRoleDraft,
    technicalRoleDraftFrom,
    openTechnicalRole,
    previewRole,
    saveRole,
    toggleRoleStatus,
    startDeleteRole,
  };
}
