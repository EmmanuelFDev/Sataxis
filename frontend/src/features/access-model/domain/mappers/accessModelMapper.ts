import type {
  AccessModelApplication,
  AccessModelPermission,
  AccessModelRole,
  AccessModelRolePermission,
  AccessModelTechnicalPlatform,
} from "../types/accessModelTypes";
import type {
  AccessModelApplicationDto,
  AccessModelPermissionDto,
  AccessModelRoleDto,
  AccessModelTechnicalPlatformDto,
} from "../../api/accessModelContracts";

export interface AccessModelRolePermissionDto {
  technicalRoleId: AccessModelRolePermission["technicalRoleId"];
  technicalPermissionId: AccessModelRolePermission["technicalPermissionId"];
}

export function mapAccessModelTechnicalPlatform(
  dto: AccessModelTechnicalPlatformDto,
): AccessModelTechnicalPlatform {
  return {
    id: dto.id,
    aliases: [dto.id],
    code: dto.code,
    name: dto.name,
  };
}

export function mapAccessModelApplication(
  dto: AccessModelApplicationDto,
): AccessModelApplication {
  return {
    id: dto.id,
    aliases: [dto.id],
    code: dto.code,
    name: dto.name,
  };
}

export function mapAccessModelRole(dto: AccessModelRoleDto): AccessModelRole {
  return {
    id: dto.id,
    aliases: [dto.id],
    code: dto.code,
    name: dto.name,
    technicalPlatformId: dto.technicalPlatformId,
    businessApplicationId: dto.businessApplicationId,
    criticality: dto.criticality,
    status: dto.status,
  };
}

export function mapAccessModelPermission(
  dto: AccessModelPermissionDto,
): AccessModelPermission {
  return {
    id: dto.id,
    aliases: [dto.id],
    code: dto.code,
    name: dto.name,
    businessApplicationId: dto.businessApplicationId,
    connectorId: dto.connectorId,
    criticality: dto.criticality,
    isCritical: ["High", "Critical"].includes(dto.criticality),
    status: dto.status,
  };
}

export function mapAccessModelRolePermission(
  dto: AccessModelRolePermissionDto,
): AccessModelRolePermission {
  return {
    technicalRoleId: dto.technicalRoleId,
    technicalPermissionId: dto.technicalPermissionId,
  };
}
