import { isDeepEqual } from '@/shared/utils/isDeepEqual';
import type { GovernedModelTaskResult } from '@/shared/governed-operations/governedModelChangeFeedback';
import type { OrganizationUnit } from '../api/organizationUnitContracts';
import { createOrganizationUnit, previewOrganizationUnitCreation, previewOrganizationUnitUpdate, updateOrganizationUnit } from '../api/organizationUnitsRepository';
import { organizationUnitPayload } from '../domain/organizationUnitModel';
import type { OrganizationUnitFormState } from '../domain/organizationUnitFormSchema';
import type { OrganizationUnitPositionsSnapshot } from '../domain/organizationUnitPositionsEditorTypes';
import { mapOrganizationUnitPositionsSnapshot } from '@/features/organization-unit-positions/services/loadOrganizationUnitPositionsSnapshot';
import { buildOrganizationUnitPositionChanges } from '../domain/buildOrganizationUnitPositionChanges';

export interface SaveOrganizationUnitCreateArgs {
  form: OrganizationUnitFormState;
  selectedPositionIds: string[];
  additionalRoleIdsByPositionId: Record<string, string[]>;
}
export interface SaveOrganizationUnitCreateResult {
  unitId: string;
  snapshot: OrganizationUnitPositionsSnapshot | null;
  reconciliationTaskId?: string;
  governedTask?: GovernedModelTaskResult | null;
}
function positions(selected: string[], roles: Record<string, string[]>) {
  return selected.map(positionId => ({ positionId, laborRoleIds: roles[positionId] ?? [] }));
}
export async function saveOrganizationUnitCreate(args: SaveOrganizationUnitCreateArgs): Promise<SaveOrganizationUnitCreateResult> {
  const result = await createOrganizationUnit(creationRequest(args));
  return { unitId: result.id, reconciliationTaskId: result.reconciliationTaskId ?? undefined, governedTask: result.governedTask,
    snapshot: result.positionSnapshot ? mapOrganizationUnitPositionsSnapshot(result.positionSnapshot).snapshot : null };
}

function creationRequest(args: SaveOrganizationUnitCreateArgs) {
  return { ...organizationUnitPayload(args.form),
    positions: positions(args.selectedPositionIds, args.additionalRoleIdsByPositionId), positionVersions: [] };
}

export function previewOrganizationUnitCreate(args: SaveOrganizationUnitCreateArgs) {
  return previewOrganizationUnitCreation(creationRequest(args));
}
export interface SaveOrganizationUnitUpdateArgs {
  currentUnit: OrganizationUnit;
  form: OrganizationUnitFormState;
  initialGeneralValues: OrganizationUnitFormState;
  initialPositionsSnapshot: OrganizationUnitPositionsSnapshot;
  selectedPositionIds: string[];
  additionalRoleIdsByPositionId: Record<string, string[]>;
}
export interface SaveOrganizationUnitUpdateResult {
  reconciliationTaskId?: string;
  governedTask?: GovernedModelTaskResult | null;
  updatedGeneral: boolean;
  updatedPositions: boolean;
  snapshot: OrganizationUnitPositionsSnapshot | null;
}
export async function saveOrganizationUnitUpdate(args: SaveOrganizationUnitUpdateArgs): Promise<SaveOrganizationUnitUpdateResult> {
  const generalDirty = !isDeepEqual({ ...args.form, operationReason: '' }, { ...args.initialGeneralValues, operationReason: '' });
  const positionsDirty = buildOrganizationUnitPositionChanges(args.initialPositionsSnapshot, args).hasChanges;
  if (!generalDirty && !positionsDirty) return { updatedGeneral: false, updatedPositions: false, snapshot: args.initialPositionsSnapshot };
  const result = await updateOrganizationUnit(args.currentUnit.id, args.currentUnit, updateRequest(args, positionsDirty));
  return { reconciliationTaskId: result.reconciliationTaskId ?? undefined, governedTask: result.governedTask,
    updatedGeneral: result.saved && generalDirty, updatedPositions: result.saved && positionsDirty,
    snapshot: result.positionSnapshot ? mapOrganizationUnitPositionsSnapshot(result.positionSnapshot).snapshot : null };
}

function updateRequest(args: SaveOrganizationUnitUpdateArgs, positionsDirty: boolean) {
  return { ...organizationUnitPayload(args.form), ...(positionsDirty ? {
    positions: positions(args.selectedPositionIds, args.additionalRoleIdsByPositionId),
    positionVersions: Object.values(args.initialPositionsSnapshot.relationsByPositionId).map(item => ({ id: item.relationId, rowVersion: item.rowVersion })),
  } : {}) };
}

export function previewOrganizationUnitEdit(args: SaveOrganizationUnitUpdateArgs) {
  const positionsDirty = buildOrganizationUnitPositionChanges(args.initialPositionsSnapshot, args).hasChanges;
  return previewOrganizationUnitUpdate(args.currentUnit, updateRequest(args, positionsDirty));
}
