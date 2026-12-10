import type { TechnicalPermissionDefinition, TechnicalRoleDefinition } from '@/features/functional-access/functionalAccessDefinitions';
import type { TechnicalPermissionModel, TechnicalRoleModel } from '@/features/functional-access/functionalAccessTypes';
import type { FunctionalAccessDraftSave } from '@/features/functional-access/functionalAccessDraftSession';
import { technicalAccessChangeOperations, type TechnicalAccessReasonOperation } from '@/features/functional-access/hooks/useTechnicalAccessReasonPolicies';
import { buildTechnicalRolePatch } from '@/features/functional-access/technicalRoleUpdate';
import { buildTechnicalPermissionPatch } from '@/features/functional-access/technicalPermissionUpdate';
import { hasCustomTechnicalPermissionOperations, hasCustomTechnicalRoleOperations } from '@/features/functional-access/technicalAccessDraftPermissions';
import type { AppDraft } from './businessApplicationTypes';
import type { AppDetail } from '../components/BusinessApplicationDetailPanels';

export interface ApplicationPermissionDraftChange {
  key: string; id: string | null; operation: 'Save' | 'Delete'; rowVersion: string | null;
  definition: TechnicalPermissionDefinition | null; model: TechnicalPermissionModel;
  operationTypes: TechnicalAccessReasonOperation[];
  original?: TechnicalPermissionModel | null;
  configureOperations?: boolean;
}
export interface ApplicationRoleDraftChange {
  key: string; id: string | null; operation: 'Save' | 'Delete'; rowVersion: string | null;
  definition: TechnicalRoleDefinition | null; model: TechnicalRoleModel;
  operationTypes: TechnicalAccessReasonOperation[];
  original?: TechnicalRoleModel | null;
  configureOperations?: boolean;
}

export function stageApplicationAccess(draft: AppDraft, saved: FunctionalAccessDraftSave, draftKey?: string): AppDraft {
  const key = draftKey ?? saved.id ?? crypto.randomUUID();
  const context = { id: key, impactedPeople: 0, pendingChanges: 0, rowVersion: saved.rowVersion,
    technicalPlatformId: saved.values.technicalPlatform[0]?.id ?? '',
    businessApplicationId: saved.values.application[0]?.id ?? '', connectorId: saved.values.connector[0]?.id ?? '' };
  if (saved.kind === 'technicalroles') {
    const previous = draft.technicalRoles?.find(item => item.key === key);
    const id = previous ? previous.id : saved.id;
    const original = previous ? previous.original : saved.original;
    const patch = id ? buildTechnicalRolePatch(original ?? {}, saved.definition, saved.rowVersion, null) : null;
    const remaining = (draft.technicalRoles ?? []).filter(item => item.key !== key);
    if (id && !patch) return { ...draft, technicalRoles: remaining.length ? remaining : undefined };
    const model: TechnicalRoleModel = { ...saved.values.technicalRoleDraft, ...context,
      destinations: [{ businessApplicationId: context.businessApplicationId, applicationName: saved.values.application[0]?.name ?? '',
        connectorId: context.connectorId, connectorName: saved.values.connector[0]?.name ?? '',
        technicalPlatformId: context.technicalPlatformId, technicalPlatformName: saved.values.technicalPlatform[0]?.name ?? '' }],
      technicalPermissions: saved.values.technicalRolePermissions, includedRoles: saved.values.includedTechnicalRoles };
    const change: ApplicationRoleDraftChange = { key, id,
      operation: 'Save', definition: saved.definition, rowVersion: previous?.rowVersion ?? (saved.rowVersion || null), model,
      original, operationTypes: id ? technicalAccessChangeOperations('technicalRole', patch?.changes ?? {}, saved.definition.status) : ['Create'],
      configureOperations: id ? patch?.changes.operations !== undefined : hasCustomTechnicalRoleOperations(saved.definition.operations) };
    return { ...draft, technicalRoles: [...remaining, change] };
  }
  const previous = draft.technicalPermissions?.find(item => item.key === key);
  const id = previous ? previous.id : saved.id;
  const original = previous ? previous.original : saved.original;
  const patch = id ? buildTechnicalPermissionPatch(original ?? {}, saved.definition, saved.rowVersion, null) : null;
  const remaining = (draft.technicalPermissions ?? []).filter(item => item.key !== key);
  if (id && !patch) return { ...draft, technicalPermissions: remaining.length ? remaining : undefined };
  const model: TechnicalPermissionModel = { ...saved.values.technicalPermissionDraft, ...context,
    technicalAccessResourceId: saved.values.technicalPermissionDraft.technicalAccessResourceId ?? '', technicalRoleIds: [] };
  const change: ApplicationPermissionDraftChange = { key, id,
    operation: 'Save', definition: saved.definition, rowVersion: previous?.rowVersion ?? (saved.rowVersion || null), model,
    original, operationTypes: id ? technicalAccessChangeOperations('technicalPermission', patch?.changes ?? {}, saved.definition.status) : ['Create'],
    configureOperations: id ? patch?.changes.operations !== undefined : hasCustomTechnicalPermissionOperations(saved.definition.operations) };
  return { ...draft, technicalPermissions: [...remaining, change] };
}

export function applicationDraftDetail(detail: AppDetail | null, draft: AppDraft | null): AppDetail | null {
  if (!draft) return detail;
  const base: AppDetail = detail ?? { application: draft, links: [], technicalRoles: [], technicalPermissions: [],
    technicalRolePermissions: [], technicalRoleCompositions: [], persons: [] };
  const permissions = draft.technicalPermissions ?? [];
  const roles = draft.technicalRoles ?? [];
  return { ...base,
    technicalPermissions: [...base.technicalPermissions.filter(item => !permissions.some(change => change.key === String(item.id))),
      ...permissions.filter(item => item.operation === 'Save').map(item => item.model)],
    technicalRoles: [...base.technicalRoles.filter(item => !roles.some(change => change.key === String(item.id))),
      ...roles.filter(item => item.operation === 'Save').map(item => item.model)],
    technicalRolePermissions: [...base.technicalRolePermissions.filter(item => !roles.some(change => change.key === String(item.technicalRoleId))),
      ...roles.filter(item => item.operation === 'Save').flatMap(item => item.definition!.technicalPermissionIds.map(id =>
        ({ technicalRoleId: item.key, technicalPermissionId: id })))],
    technicalRoleCompositions: [...base.technicalRoleCompositions.filter(item => !roles.some(change => change.key === String(item.receivingTechnicalRoleId))),
      ...roles.filter(item => item.operation === 'Save').flatMap(item => item.definition!.roleRelations.map(relation =>
        ({ receivingTechnicalRoleId: item.key, ...relation })))],
  };
}
