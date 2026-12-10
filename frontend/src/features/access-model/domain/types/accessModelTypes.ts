import type { EntityId } from "../../../../shared/entityId";

export interface AccessModelTechnicalPlatform {
  id: EntityId;
  aliases: EntityId[];
  code: string;
  name: string;
}

export interface AccessModelApplication {
  id: EntityId;
  aliases: EntityId[];
  code: string;
  name: string;
}

export interface AccessModelRole {
  id: EntityId;
  aliases: EntityId[];
  code: string;
  name: string;
  technicalPlatformId: EntityId;
  businessApplicationId: EntityId;
  criticality: string;
  status: string;
}

export interface AccessModelPermission {
  id: EntityId;
  aliases: EntityId[];
  code: string;
  name: string;
  businessApplicationId: EntityId;
  connectorId: EntityId;
  criticality: string;
  isCritical: boolean;
  status: string;
}

export interface AccessModelRolePermission {
  technicalRoleId: EntityId;
  technicalPermissionId: EntityId;
}

export interface AccessModelData {
  technicalPlatforms: AccessModelTechnicalPlatform[];
  applications: AccessModelApplication[];
  roles: AccessModelRole[];
  permissions: AccessModelPermission[];
  rolePermissions: AccessModelRolePermission[];
}

export interface AccessModelRow {
  role: AccessModelRole;
  technicalPlatform: string;
  application: string;
  permissions: AccessModelPermission[];
}

export interface AccessModelKpis {
  roles: number;
  permissions: number;
  rolePermissions: number;
  withoutPermissions: number;
  criticalPermissions: number;
}
