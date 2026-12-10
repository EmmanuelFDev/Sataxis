import { api } from '@/services/api';
import { mapTechnicalAccessItemFromWire, type TechnicalAccessCatalogItemWireDto } from '@/features/catalog/technicalAccessTypes';
import type { TechnicalRoleModel, TechnicalRoleRelationModel } from './functionalAccessTypes';

export type TechnicalRoleModelWireDto = Omit<TechnicalRoleModel, 'technicalPermissions' | 'includedRoles' | 'includedTechnicalRoles' | 'roleRelations'> & {
  technicalPermissions: TechnicalAccessCatalogItemWireDto[];
  includedRoles: TechnicalAccessCatalogItemWireDto[];
  roleRelations: Array<Omit<TechnicalRoleRelationModel, 'role'> & { role?: TechnicalAccessCatalogItemWireDto | null }>;
};

export function mapTechnicalRoleModelFromWire(wire: TechnicalRoleModelWireDto): TechnicalRoleModel {
  return {
    ...wire,
    technicalPermissions: wire.technicalPermissions.map(mapTechnicalAccessItemFromWire),
    includedRoles: wire.includedRoles.map(mapTechnicalAccessItemFromWire),
    roleRelations: wire.roleRelations.map(relation => ({ ...relation,
      role: relation.role ? mapTechnicalAccessItemFromWire(relation.role) : null })),
  };
}

export async function requestTechnicalRoleModel(path: string, options?: Parameters<typeof api.raw>[1], signal?: AbortSignal): Promise<TechnicalRoleModel> {
  return mapTechnicalRoleModelFromWire(await api.raw<TechnicalRoleModelWireDto>(path, { ...options, signal: signal ?? options?.signal }));
}
