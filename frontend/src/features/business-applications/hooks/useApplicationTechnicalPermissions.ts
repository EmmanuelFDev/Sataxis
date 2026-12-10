import { useRef, useState } from 'react';
import { buildTechnicalPermissionPatch } from '../../functional-access/technicalPermissionUpdate';
import { api } from '../../../services/api';
import { type AnyRecord } from '../../../utils/display';
import type { AppDetail } from '../components/BusinessApplicationDetailPanels';
import { isTechnicalAccessResourceType } from '../../../shared/constants/technicalAccessResourceTypes';
import {
  applyDefaultCommandTemplates,
  governedWorkActiveOf,
  parsePermissionSpec,
  payloadFromPermissionDraft,
  valueOf,
  type ActiveTab,
  type ConfirmState,
  type TechnicalPermissionDraft,
} from '../domain/businessApplicationModel';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import {
  extractGovernedResultMetadata,
  useGovernedOperationToast,
} from '@/shared/governed-operations/GovernedOperationToastProvider';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { approvalPreviewConfirmation, catalogApprovalMessage, type ApprovalPreview } from '@/shared/governed-operations/approvalPreview';
import { technicalAccessChangeOperations, useTechnicalAccessReasonPolicies } from '@/features/functional-access/hooks/useTechnicalAccessReasonPolicies';
import type { ActionExecutionMode } from '../../access-approval-policy/domain/accessApprovalPolicyTypes';
import { canToggleConfiguredStatus, isActiveConfiguredStatus } from '@/shared/status/configuredStatus';

interface ApplicationPermissionsOptions {
  detail: AppDetail | null;
  connectors: AnyRecord[];
  connectorMap: Map<string, AnyRecord>;
  deleteMode: ActionExecutionMode;
  setNotice: (notice: string) => void;
  setConfirm: (state: ConfirmState | null) => void;
  reloadDetail: (tab?: ActiveTab) => Promise<void>;
}

export function useApplicationTechnicalPermissions({
  detail,
  connectors,
  connectorMap,
  deleteMode,
  setNotice,
  reloadDetail,
}: ApplicationPermissionsOptions) {
  const { notifyError } = useToastNotification();
  const { trackOperation } = useGovernedOperationToast();
  const resolveReasonPolicy = useTechnicalAccessReasonPolicies();
  const [technicalPermissionDraft, setPermissionDraft] = useState<TechnicalPermissionDraft | null>(null);
  const baseline = useRef<{ id: string; rowVersion: string; payload: Record<string, unknown>; resource?: AnyRecord } | null>(null);

  function connectorForPermission(permission: AnyRecord) {
    const connectorId = String(permission.connectorId ?? '');
    return connectorMap.get(connectorId) ?? [...connectorMap.values()].find(connector => connector.id === connectorId);
  }

  function technicalPermissionDraftFrom(permission?: AnyRecord): TechnicalPermissionDraft {
    const connector = permission
      ? connectorForPermission(permission)
      : detail?.links.map(link => {
        const connectorId = String(link.connectorId ?? '');
        return connectorMap.get(connectorId) ?? [...connectorMap.values()].find(item => item.id === connectorId);
      }).filter(Boolean)[0] ?? connectors[0];
    const draft = parsePermissionSpec(permission, connector);
    if (permission && detail) {
      const technicalPermissionId = permission.id;
      draft.roleIds = detail.technicalRolePermissions
        .filter(row => row.technicalPermissionId === technicalPermissionId)
        .map(row => String(row.technicalRoleId ?? ''))
        .filter(Boolean);
    }
    return draft.platformKind === 'Active Directory' ? draft : applyDefaultCommandTemplates(draft, connector);
  }

  async function openTechnicalPermission(permission: AnyRecord) {
    if (governedWorkActiveOf(detail?.application) || governedWorkActiveOf(permission)) {
      setNotice('La Aplicación o el Permiso Técnico tiene un cambio gobernado en curso.');
      return;
    }
    const id = permission.id;
    if (!id) { setNotice('El Permiso Técnico no tiene identificador válido.'); return; }
    const [model, effectiveGrantGovernancePolicy, effectiveRevokeGovernancePolicy] = await Promise.all([
      api.raw<AnyRecord>(`/api/technicalaccessmodels/technicalpermissions/${id}`),
      api.raw<AnyRecord>(`/api/accessgovernancepolicies/effective/technicalpermissions/${id}?operation=Grant`),
      api.raw<AnyRecord>(`/api/accessgovernancepolicies/effective/technicalpermissions/${id}?operation=Revoke`),
    ]);
    if (model.modelChangeTaskId) { setNotice('El Permiso Técnico tiene una propuesta pendiente. Consultá la tarea desde su ficha en el catálogo técnico.'); return; }
    const resource = (model.resource ?? model.Resource) as AnyRecord | undefined;
    const combined = {
      ...permission,
      ...model,
      effectiveGrantGovernancePolicy,
      effectiveRevokeGovernancePolicy,
      objectPath: valueOf(resource, 'resourcePath'),
      externalReference: valueOf(resource, 'externalReference'),
      remediationKey: valueOf(resource, 'externalReference'),
    };
    const draft = technicalPermissionDraftFrom(combined);
    draft.roleIds = ((model.technicalRoleIds ?? []) as unknown[]).map(String);
    const operations = (model.operations ?? model.Operations ?? []) as AnyRecord[];
    const command = (operationType: string) => {
      const operation = operations.find(row => valueOf(row, 'operationType') === operationType);
      return valueOf(operation, 'commandTemplate') || valueOf(operation, 'effectiveCommandTemplate');
    };
    draft.grantCommandTemplate = command('Grant');
    draft.revokeCommandTemplate = command('Revoke');
    draft.verificationCommandTemplate = command('Verify');
    draft.queryCommandTemplate = command('Query');
    draft.rollbackCommandTemplate = command('Rollback');
    baseline.current = { id: String(id), rowVersion: String(model.rowVersion ?? ''),
      payload: structuredClone(buildPermissionPayload(draft, resource)), resource: resource ? structuredClone(resource) : undefined };
    setPermissionDraft(draft);
  }

  function buildPermissionPayload(draft: TechnicalPermissionDraft, loadedResource?: AnyRecord) {
    if (!detail) throw new Error('No se pudo cargar la Aplicación del Permiso Técnico.');
    const connector = connectorMap.get(draft.connectorId)
      ?? [...connectorMap.values()].find(item => item.id === draft.connectorId);
    const specification = payloadFromPermissionDraft(draft, detail.application, connector);
    const existingResource = loadedResource ?? (baseline.current?.id === draft.id ? baseline.current?.resource : undefined);
    const reusesResource = existingResource && String(existingResource.id) === draft.technicalAccessResourceId;
    const customSql = !draft.accessMechanismId && draft.platformKind === 'SQL Server' && draft.sqlProvisioningMode === 'SQL personalizado';
    const inheritedOperation = (operationType: string) => ({ operationType, executionMode: 'InheritConnector', commandTemplate: null, timeoutSeconds: null, maxRetries: null, idempotencyMode: null, status: 'Active' });
    const explicitOperation = (operationType: string, commandTemplate: string) => ({ operationType, executionMode: 'Automatic', commandTemplate, timeoutSeconds: 60, maxRetries: 0, idempotencyMode: 'None', status: 'Active' });
    const operations = [
      customSql ? explicitOperation('Query', draft.queryCommandTemplate) : inheritedOperation('Query'),
      customSql ? explicitOperation('Grant', draft.grantCommandTemplate) : { ...inheritedOperation('Grant'), executionMode: draft.supportsAutomaticProvisioning ? 'InheritConnector' : 'Unavailable' },
      customSql ? explicitOperation('Revoke', draft.revokeCommandTemplate) : { ...inheritedOperation('Revoke'), executionMode: draft.supportsAutomaticRemoval ? 'InheritConnector' : 'Unavailable' },
      customSql ? explicitOperation('Verify', draft.verificationCommandTemplate) : inheritedOperation('Verify'),
      customSql ? draft.rollbackCommandTemplate.trim()
        ? explicitOperation('Rollback', draft.rollbackCommandTemplate)
        : { ...inheritedOperation('Rollback'), executionMode: 'Unavailable' }
        : inheritedOperation('Rollback'),
    ];
    return {
      code: specification.code,
      name: specification.name,
      businessApplicationId: specification.businessApplicationId,
      connectorId: specification.connectorId,
      accessMechanismId: specification.accessMechanismId,
      technicalAccessResourceId: draft.technicalAccessResourceId ?? null,
      resource: {
        code: draft.resourceCode.trim() || `RES-${draft.code.trim()}`.slice(0, 64),
        name: draft.resourceName.trim() || draft.name.trim(),
        resourceType: specification.resourceType,
        externalReference: specification.externalReference || null,
        externalReferenceType: specification.externalReference ? specification.externalReferenceType : null,
        externalScope: specification.externalScope || null,
        resourcePath: specification.objectPath || null,
        description: reusesResource ? valueOf(existingResource, 'description') || null : specification.description || null,
      },
      action: specification.action,
      accessRight: specification.accessRight,
      description: draft.id ? draft.description.trim() : specification.description,
      criticality: specification.criticality,
      status: specification.status,
      rowVersion: draft.rowVersion ?? null,
      reason: draft.reason.trim() || null,
      operations,
    };
  }

  async function savePermission() {
    if (!detail || !technicalPermissionDraft) return;
    const current = detail.technicalPermissions.find(permission =>
      String(permission.id ?? '') === technicalPermissionDraft.id);
    if (governedWorkActiveOf(detail.application) || governedWorkActiveOf(current)) {
      setNotice('La Aplicación o el Permiso Técnico tiene un cambio gobernado en curso.');
      return;
    }
    if (!technicalPermissionDraft.code.trim() || !technicalPermissionDraft.name.trim()) { setNotice('Código y nombre del permiso técnico son obligatorios.'); return; }
    if (!technicalPermissionDraft.connectorId) { setNotice('Seleccioná el conector que leerá, asignará y revocará este permiso.'); return; }
    const isActiveDirectory = technicalPermissionDraft.platformKind === 'Active Directory';
    const activeDirectoryGroups = technicalPermissionDraft.adGroups.split(/[;,\n]+/).map(value => value.trim()).filter(Boolean);
    if (isActiveDirectory && activeDirectoryGroups.length !== 1) { setNotice('Indicá un único sAMAccountName exacto del grupo de Active Directory.'); return; }
    if (!isActiveDirectory && (!technicalPermissionDraft.resourceCode.trim() || !technicalPermissionDraft.resourceName.trim())) { setNotice('ID interno y nombre del recurso técnico son obligatorios.'); return; }
    if (!isActiveDirectory && !isTechnicalAccessResourceType(technicalPermissionDraft.resourceType)) { setNotice('Seleccioná un tipo de recurso admitido.'); return; }
    if (technicalPermissionDraft.platformKind === 'SQL Server') {
      const mode = technicalPermissionDraft.sqlProvisioningMode;
      if (mode === 'Tabla de permisos (INSERT / DELETE / SELECT)' && (!technicalPermissionDraft.accessMechanismId || !technicalPermissionDraft.sqlRoleValue.trim())) {
        setNotice('Seleccioná la configuración de tabla del Conector e indicá el valor del permiso.'); return;
      }
      if (mode === 'Membresía de rol de base' && !technicalPermissionDraft.sqlRoleValue.trim()) { setNotice('Indicá el rol de base de datos que se asignará.'); return; }
      if (mode === 'GRANT / REVOKE sobre objeto' && (!technicalPermissionDraft.sqlTable.trim() || !technicalPermissionDraft.sqlPermissionVerb.trim())) { setNotice('Indicá el objeto SQL y el permiso que se otorgará.'); return; }
      if (mode === 'SQL personalizado' && !technicalPermissionDraft.accessMechanismId && (!technicalPermissionDraft.queryCommandTemplate.trim() || !technicalPermissionDraft.grantCommandTemplate.trim() || !technicalPermissionDraft.revokeCommandTemplate.trim() || !technicalPermissionDraft.verificationCommandTemplate.trim())) {
        setNotice('El modo SQL personalizado requiere consulta previa, asignación, revocación y verificación.'); return;
      }
    }
    try {
      const permissionPayload = buildPermissionPayload(technicalPermissionDraft);
      if (technicalPermissionDraft.id) {
        const original = baseline.current;
        if (!original || original.id !== technicalPermissionDraft.id) throw new Error('Falta la versión original. Volvé a abrir el Permiso Técnico.');
        const patch = buildTechnicalPermissionPatch(original.payload, permissionPayload, original.rowVersion, null);
        if (!patch) { setNotice('No hay cambios para guardar.'); return; }
        const policy = resolveReasonPolicy('technicalPermission',
          technicalAccessChangeOperations('technicalPermission', patch.changes, permissionPayload.status));
        if (!policy) return;
        const message = '¿Querés guardar el Permiso Técnico?';
        const preview = policy.requiredByApproval ? await api.post<ApprovalPreview>(
          `/api/technicalaccessmodels/technicalpermissions/${technicalPermissionDraft.id}/approval-preview`, patch, { query: true }) : null;
        const reason = await confirmOperationReason('edit', policy, technicalPermissionDraft.reason,
          value => setPermissionDraft(current => current ? { ...current, reason: value } : current),
          { message, confirmLabel: 'Guardar', ...(preview ? approvalPreviewConfirmation(preview, message) : undefined) });
        if (reason === null) return;
        const saved = await api.raw<AnyRecord>(`/api/technicalaccessmodels/technicalpermissions/${technicalPermissionDraft.id}`, {
          method: 'PATCH', body: JSON.stringify({ ...patch, operationReason: reason.trim() || null }),
        });
        const meta = extractGovernedResultMetadata(saved, String(technicalPermissionDraft.id));
        trackOperation({
          kind: 'technicalPermission',
          action: 'update',
          entityId: String(technicalPermissionDraft.id),
          taskId: meta.taskId,
          initialStatus: meta.initialStatus,
          itemLabel: String(technicalPermissionDraft.name || saved.name || '').trim(),
        });
      } else {
        const policy = resolveReasonPolicy('technicalPermission', ['Create']);
        if (!policy) return;
        const message = '¿Querés crear el Permiso Técnico?';
        const preview = policy.requiredByApproval ? await api.post<ApprovalPreview>(
          '/api/technicalaccessmodels/technicalpermissions/approval-preview', permissionPayload, { query: true }) : null;
        const reason = await confirmOperationReason('create', policy, technicalPermissionDraft.reason,
          value => setPermissionDraft(current => current ? { ...current, reason: value } : current),
          { message, confirmLabel: 'Crear', ...(preview ? approvalPreviewConfirmation(preview, message) : undefined) });
        if (reason === null) return;
        const saved = await api.raw<AnyRecord>('/api/technicalaccessmodels/technicalpermissions', {
          method: 'POST', body: JSON.stringify({ ...permissionPayload, reason: reason.trim() || null }),
        });
        const meta = extractGovernedResultMetadata(saved);
        trackOperation({
          kind: 'technicalPermission',
          action: 'create',
          entityId: String(saved.id ?? meta.entityId ?? ''),
          taskId: meta.taskId,
          initialStatus: meta.initialStatus,
          itemLabel: String(technicalPermissionDraft.name || saved.name || '').trim(),
        });
      }
      setPermissionDraft(null);
      setNotice('');
      await reloadDetail('permisos');
    } catch (err) { setNotice(err instanceof Error ? err.message : 'No se pudo guardar el permiso técnico.'); }
  }

  async function togglePermissionStatus(permission: AnyRecord) {
    if (governedWorkActiveOf(detail?.application) || governedWorkActiveOf(permission)) {
      notifyError('La Aplicación o el Permiso Técnico tiene un cambio gobernado en curso.');
      return;
    }
    try {
      const model = await api.raw<AnyRecord>(`/api/technicalaccessmodels/technicalpermissions/${permission.id}`);
      if (model.modelChangeTaskId) throw new Error('El Permiso Técnico tiene un cambio gobernado en curso.');
      if (!canToggleConfiguredStatus(model.status)) throw new Error('El estado configurado del Permiso Técnico no admite la acción rápida Activar/Desactivar.');
      const activate = !isActiveConfiguredStatus(model.status);
      const policy = resolveReasonPolicy('technicalPermission', [activate ? 'Activate' : 'Deactivate']);
      if (!policy) return;
      const rowVersion = String(model.rowVersion ?? '');
      const message = await catalogApprovalMessage(policy.requiredByApproval, 'TechnicalPermission', String(permission.id), activate ? 'Activate' : 'Deactivate',
        `¿Querés ${activate ? 'activar' : 'desactivar'} el Permiso Técnico «${valueOf(model, 'name', 'code')}»?`, rowVersion);
      const reason = await confirmOperationReason('edit', policy, '', () => {}, {
        message,
        confirmLabel: activate ? 'Activar' : 'Desactivar', cancelLabel: 'Cancelar',
      });
      if (reason === null) return;
      const patch = buildTechnicalPermissionPatch(model, { ...model, status: activate ? 'Active' : 'Inactive' }, rowVersion,
        reason);
      if (!patch) return;
      const saved = await api.raw<AnyRecord>(`/api/technicalaccessmodels/technicalpermissions/${permission.id}`, { method: 'PATCH', body: JSON.stringify(patch) });
      const meta = extractGovernedResultMetadata(saved, String(permission.id));
      trackOperation({
        kind: 'technicalPermission',
        action: activate ? 'activate' : 'deactivate',
        entityId: String(permission.id),
        taskId: meta.taskId,
        initialStatus: meta.initialStatus,
        itemLabel: valueOf(model, 'name', 'code'),
      });
      setNotice('');
      await reloadDetail('permisos');
    } catch (error) {
      notifyError(error instanceof Error ? error.message : 'No se pudo cambiar el estado del Permiso Técnico.');
    }
  }

  async function startDeletePermission(permission: AnyRecord) {
    if (governedWorkActiveOf(detail?.application) || governedWorkActiveOf(permission)) {
      notifyError('La Aplicación o el Permiso Técnico ya tiene un cambio gobernado en curso.');
      return;
    }
    const governed = deleteMode === 'Governed';
    const policy = resolveReasonPolicy('technicalPermission', ['Delete']);
    if (!policy) return;
    try {
        const id = permission.id ? String(permission.id) : '';
        if (!id) throw new Error('El Permiso Técnico no tiene identificador válido.');
        const message = await catalogApprovalMessage(policy.requiredByApproval, 'TechnicalPermission', id, 'Delete', governed
          ? `Se solicitará la eliminación de ${valueOf(permission, 'name', 'code')}. Seguirá vigente hasta que el Worker aplique la tarea.`
          : `Se eliminará lógicamente ${valueOf(permission, 'name', 'code')}.`);
        const reason = await confirmOperationReason('edit', policy, '', () => {}, {
          title: 'Eliminar permiso técnico', message, confirmLabel: 'Eliminar', cancelLabel: 'Cancelar',
        });
        if (reason === null) return;
        const result = await api.raw<unknown>(`/api/technicalpermissions/${id}`, {
          method: 'DELETE', body: JSON.stringify({ operationReason: reason.trim() || null }),
        });
        const meta = extractGovernedResultMetadata(result, id);
        trackOperation({
          kind: 'technicalPermission',
          action: 'delete',
          entityId: id,
          taskId: meta.taskId,
          initialStatus: meta.initialStatus,
          itemLabel: valueOf(permission, 'name', 'code'),
        });
        setNotice('');
        await reloadDetail('permisos');
    } catch (error) { notifyError(error); }
  }

  return {
    technicalPermissionDraft,
    setPermissionDraft,
    technicalPermissionDraftFrom,
    openTechnicalPermission,
    savePermission,
    togglePermissionStatus,
    startDeletePermission,
  };
}
