import { requestTechnicalRoleModel } from '@/features/functional-access/technicalRoleModelApi';
import { useState } from 'react';
import { api } from '@/services/api';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import type { AnyRecord } from '@/utils/display';
import type { TechnicalAccessItem } from '@/features/catalog/technicalAccessTypes';
import type { FunctionalAccessDraftSession } from '@/features/functional-access/functionalAccessDraftSession';
import type { TechnicalPermissionModel, TechnicalRoleModel } from '@/features/functional-access/functionalAccessTypes';
import type { AppDraft } from '../domain/businessApplicationTypes';
import { applicationDraftDetail, stageApplicationAccess } from '../domain/applicationTechnicalDraft';
import type { AppDetail } from '../components/BusinessApplicationDetailPanels';
import { buildTechnicalPermissionDefinition, buildTechnicalRoleDefinition } from '@/features/functional-access/functionalAccessDefinitions';
import { emptyFunctionalAccessForm } from '@/features/functional-access/functionalAccessFormValues';
import type { Dispatch, SetStateAction } from 'react';
import { canToggleConfiguredStatus } from '@/shared/status/configuredStatus';

type AccessKind = 'technicalroles' | 'technicalpermissions';
export function useApplicationTechnicalDrafts(draft: AppDraft | null, setDraft: Dispatch<SetStateAction<AppDraft | null>>,
  detail: AppDetail | null, connectors: AnyRecord[], applicationKey: string) {
  const { notifyError, notifySuccess } = useToastNotification();
  const [busy, setBusy] = useState(false);
  const projected = applicationDraftDetail(detail, draft);
  const lookup = (item: AnyRecord): TechnicalAccessItem => ({ id: String(item.id), code: String(item.code ?? ''),
    name: String(item.name ?? ''), description: String(item.description ?? ''), status: String(item.status ?? 'Active'),
    criticality: String(item.criticality ?? 'Medium'), connectorId: String(item.connectorId ?? ''),
    businessApplicationId: String(item.businessApplicationId ?? draft?.id ?? applicationKey),
    technicalPlatformId: String(item.technicalPlatformId ?? ''), kind: item.kind === 'Permission' ? 'Permission' : 'Role' });
  function session(kind: AccessKind, id?: string): FunctionalAccessDraftSession | undefined {
    if (!draft) return;
    const staged = kind === 'technicalroles' ? draft.technicalRoles?.find(item => item.key === id)
      : draft.technicalPermissions?.find(item => item.key === id);
    const persistedId = staged ? staged.id : id ?? null;
    const selectedConnectors = draft.connectorIds ?? detail?.links.map(item => String(item.connectorId)) ?? [];
    return { application: { id: draft.id ?? applicationKey, name: draft.name || 'Nueva Aplicación', code: draft.code },
      isNewApplication: !draft.id,
      connectors: connectors.filter(item => selectedConnectors.includes(String(item.id))).map(item =>
        ({ id: String(item.id), name: String(item.name ?? ''), code: String(item.code ?? '') })),
      model: staged?.model, roles: (projected?.technicalRoles ?? []).map(lookup),
      permissions: (projected?.technicalPermissions ?? []).map(item => ({ ...lookup(item), kind: 'Permission' })),
      onSave: saved => setDraft(current => current ? stageApplicationAccess(current,
        { ...saved, id: persistedId }, staged?.key) : current) };
  }
  async function model(kind: AccessKind, id: string) {
    const staged = kind === 'technicalroles' ? draft?.technicalRoles?.find(item => item.key === id)
      : draft?.technicalPermissions?.find(item => item.key === id);
    if (staged) return staged.model;
    return kind === 'technicalroles'
      ? requestTechnicalRoleModel(`/api/technicalaccessmodels/technicalroles/${id}`)
      : api.raw<TechnicalPermissionModel>(`/api/technicalaccessmodels/technicalpermissions/${id}`);
  }
  async function remove(kind: AccessKind, item: AnyRecord) {
    if (!draft || busy) return;
    setBusy(true);
    try {
      const id = String(item.id);
      const loaded = await model(kind, id);
      if (loaded.modelChangeTaskId) throw new Error('El acceso tiene una propuesta en curso.');
      if (!loaded.connectorId || !loaded.technicalPlatformId)
        throw new Error('El contenedor lógico se administra desde el catálogo de Roles Técnicos.');
      setDraft(current => {
        if (!current) return current;
        if (kind === 'technicalroles') {
          const existing = current.technicalRoles?.find(value => value.key === id);
          return { ...current, technicalRoles: [...(current.technicalRoles ?? []).filter(value => value.key !== id),
            ...(existing && !existing.id ? [] : [{ key: id, id, operation: 'Delete' as const, rowVersion: existing?.rowVersion ?? loaded.rowVersion,
              definition: null, model: loaded as TechnicalRoleModel, operationTypes: ['Delete' as const] }])] };
        }
        const existing = current.technicalPermissions?.find(value => value.key === id);
        return { ...current, technicalPermissions: [...(current.technicalPermissions ?? []).filter(value => value.key !== id),
          ...(existing && !existing.id ? [] : [{ key: id, id, operation: 'Delete' as const, rowVersion: existing?.rowVersion ?? loaded.rowVersion,
            definition: null, model: loaded as TechnicalPermissionModel, operationTypes: ['Delete' as const] }])] };
      });
      notifySuccess('Eliminación incorporada al borrador. Se enviará al guardar la Aplicación.');
    } catch (error) { notifyError(error); }
    finally { setBusy(false); }
  }
  async function toggle(kind: AccessKind, item: AnyRecord) {
    if (!draft || busy) return;
    setBusy(true);
    try {
      const id = String(item.id);
      const loaded = await model(kind, id);
      if (loaded.modelChangeTaskId) throw new Error('El acceso tiene una propuesta en curso.');
      if (!canToggleConfiguredStatus(loaded.status)) throw new Error('El estado configurado del acceso no admite Activar/Desactivar.');
      if (!loaded.connectorId || !loaded.technicalPlatformId)
        throw new Error('El contenedor lógico se administra desde el catálogo de Roles Técnicos.');
      const status = loaded.status === 'Active' ? 'Inactive' : 'Active';
      const values = emptyFunctionalAccessForm();
      values.application = [{ id: draft.id ?? applicationKey, name: draft.name, code: draft.code }];
      values.connector = [{ id: loaded.connectorId, name: '', code: '' }];
      values.technicalPlatform = [{ id: loaded.technicalPlatformId, name: '', code: '' }];
      if (kind === 'technicalroles') {
        const role = loaded as TechnicalRoleModel;
        values.technicalRoleDraft = { ...role, status, technicalAccessResourceId: role.technicalAccessResourceId ?? null,
          resource: role.resource ?? values.technicalRoleDraft.resource, reason: '' };
        values.technicalRolePermissions = role.technicalPermissions;
        values.includedTechnicalRoles = role.includedRoles ?? role.includedTechnicalRoles ?? [];
        setDraft(current => current ? stageApplicationAccess(current, { kind, id, values,
          definition: buildTechnicalRoleDefinition(values, role.rowVersion), rowVersion: role.rowVersion,
          original: role }) : current);
      } else {
        const permission = loaded as TechnicalPermissionModel;
        values.technicalPermissionDraft = { ...permission, status, reason: '' };
        setDraft(current => current ? stageApplicationAccess(current, { kind, id, values,
          definition: buildTechnicalPermissionDefinition(values, permission.rowVersion), rowVersion: permission.rowVersion,
          original: permission }) : current);
      }
      notifySuccess('Cambio de estado incorporado al borrador. Se enviará al guardar la Aplicación.');
    } catch (error) { notifyError(error); }
    finally { setBusy(false); }
  }
  return { projected, session, remove, toggle, busy };
}
