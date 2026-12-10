import { api } from "../../../services/api";
import {
  mapAccessModelApplication,
  mapAccessModelPermission,
  mapAccessModelRole,
  mapAccessModelRolePermission,
  mapAccessModelTechnicalPlatform,
  type AccessModelRolePermissionDto,
} from "../domain/mappers/accessModelMapper";
import type { AccessModelData } from "../domain/types/accessModelTypes";
import type {
  AccessModelApplicationDto,
  AccessModelTechnicalPlatformDto,
  BusinessApplicationTechnicalAccessModelDto,
} from "./accessModelContracts";

export async function getAccessModel(): Promise<AccessModelData> {
  const [technicalPlatforms, applications] = await Promise.all([
    api.list<AccessModelTechnicalPlatformDto>("technicalplatforms", 1, 1000),
    api.list<AccessModelApplicationDto>("applications", 1, 1000),
  ]);
  const applicationModels = await Promise.all(applications.items.map(async application => {
    const id = application.id;
    return api.raw<BusinessApplicationTechnicalAccessModelDto>(
      `/api/technicalaccessmodels/applications/${id}`,
    );
  }));
  const roles = applicationModels.flatMap(model => model.technicalRoles);
  const permissions = applicationModels.flatMap(model => model.technicalPermissions);
  const rolePermissions: AccessModelRolePermissionDto[] = permissions.flatMap(permission => {
    const technicalPermissionId = permission.id;
    return permission.technicalRoleIds.map(technicalRoleId => ({
      technicalRoleId,
      technicalPermissionId,
    }));
  });

  return {
    technicalPlatforms: technicalPlatforms.items.map(mapAccessModelTechnicalPlatform),
    applications: applications.items.map(mapAccessModelApplication),
    roles: roles.map(mapAccessModelRole),
    permissions: permissions.map(mapAccessModelPermission),
    rolePermissions: rolePermissions.map(mapAccessModelRolePermission),
  };
}
