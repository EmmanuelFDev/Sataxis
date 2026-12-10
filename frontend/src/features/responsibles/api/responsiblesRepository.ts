import { api } from "../../../services/api";
import {
  mapResponsibleRow,
  type ResponsibleRowDto,
} from "../domain/mappers/responsibleMapper";
import type { ResponsibleRow } from "../domain/types/responsibleTypes";
import type { EntityId } from '@/shared/entityId';
import type { AnyRecord } from '@/utils/display';
import { getTechnicalPlatform, updateTechnicalPlatform } from '@/features/technical-platforms/api/technicalPlatformsRepository';
import { applicationEditable, updateApplication } from '@/features/business-applications/api/businessApplicationUpdate';
import { validatePersonFunctionDraft } from '@/shared/hooks/usePersonFunctionPolicy';
import { getPositionLaborRoleModel, updatePositionLaborRoleModel } from '@/features/positions/api/positionsRepository';
import { mapFormToSaveRequest, mapPositionToForm } from '@/features/positions/domain/positionMapper';

export async function listResponsibleRows(signal?: AbortSignal) {
  const rows = await api.raw<ResponsibleRowDto[]>("/api/responsibles", { signal: signal });
  return rows.map(mapResponsibleRow);
}

export async function getResponsibleRow(id: string, signal?: AbortSignal): Promise<ResponsibleRow | null> {
  const rows = await listResponsibleRows(signal);
  return rows.find((row) => row.id === id) ?? null;
}

export async function assignResponsible(row: ResponsibleRow, personId: EntityId | null, reason = ''): Promise<{ pending: boolean } | void> {
  if (!row.rowVersion) throw new Error('Falta la versión original. Recargue los datos antes de guardar.');
  if (row.scope === 'Posición laboral') {
    if (row.ownerField !== 'responsiblePersonId') throw new Error('Responsabilidad inválida para Posición laboral.');
    if ((row.personId ?? null) === personId) return;
    const position = await getPositionLaborRoleModel(row.objectId);
    requireOriginalVersion(row.rowVersion, position.rowVersion);
    const baseline = mapFormToSaveRequest(mapPositionToForm(position), row.rowVersion);
    const result = await updatePositionLaborRoleModel(row.objectId, {
      ...baseline, responsiblePersonId: personId, operationReason: reason.trim() || null,
    }, baseline);
    return { pending: Boolean(result.modelChangeTaskId) };
  }
  const commonOwner = row.ownerField === 'functionalOwnerPersonId' || row.ownerField === 'technicalOwnerPersonId';
  if (row.scope === 'Plataforma Técnica') {
    if (!commonOwner && row.ownerField !== 'securityOwnerPersonId') throw new Error('Responsabilidad inválida para Plataforma Técnica.');
    if ((row.personId ?? null) === personId) return;
    const platform = await getTechnicalPlatform(row.objectId);
    requireOriginalVersion(row.rowVersion, platform.rowVersion);
    await updateTechnicalPlatform(platform, { [row.ownerField]: personId });
    return;
  }
  if (row.scope === 'Aplicación') {
    if (!commonOwner) throw new Error('Responsabilidad inválida para Aplicación.');
    if ((row.personId ?? null) === personId) return;
    const application = await api.raw<AnyRecord>(`/api/applications/${row.objectId}`);
    requireOriginalVersion(row.rowVersion, application.rowVersion);
    const proposed = { ...applicationEditable(application), [row.ownerField]: personId };
    await validatePersonFunctionDraft({
      entityType: 'BusinessApplication', entityId: row.objectId, status: proposed.status,
      functions: { FunctionalOwner: proposed.functionalOwnerPersonId, TechnicalOwner: proposed.technicalOwnerPersonId },
    });
    await updateApplication(application, { [row.ownerField]: personId });
    return;
  }
  throw new Error('Ámbito de responsabilidad inválido.');
}

function requireOriginalVersion(original: string, current: unknown) {
  if (current !== original) throw new Error('La entidad cambió. Recargue y revise la edición del responsable.');
}
