import type { EntityId } from "@/shared/entityId";
import type { GovernedOperationSummary } from "@/shared/governed-operations/governedOperationSchema";
import type { SysUserAssignmentState } from '@/features/sysusers/domain/sysSecurityAssignmentTypes';

export type SysGroupInput = {
  code: string;
  name: string;
  description: string;
  groupSource: string;
  externalAccountName: string;
  isActive: boolean;
  operationReason?: string | null;
};

export type SysGroupSource = "Internal" | "ActiveDirectory";

export type SysGroupFormState = SysGroupInput & {
  operationReason: string;
  sysRoleIds: EntityId[];
  sysUserIds: EntityId[];
};

export type SysGroup = SysGroupInput & {
  id: EntityId;
  rowVersion: string;
  isSystemGroup: boolean;
  sysRoleIds: EntityId[];
  sysUserIds: EntityId[];
  sysRoleCollectionVersion: string;
  sysUserCollectionVersion: string;
  assignedRoles: SysGroupRoleState[];
  assignedUsers: SysUserAssignmentState[];
  deletionPending: boolean;
  deletionTaskId: EntityId | null;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  creationPending?: boolean;
  governedTask?: import('@/shared/governed-operations/governedModelChangeFeedback').GovernedModelTaskResult | null;
  createdAt?: string;
  updatedAt?: string | null;
};

export type SysGroupRoleState = {
  id: EntityId;
  code: string;
  name: string;
  description: string;
  isSystemRole: boolean;
  roleIsActive: boolean;
  assigned: boolean;
  isSystemAssignment: boolean;
};

export type SysRoleResponse = {
  id: EntityId;
  code: string;
  name: string;
  description: string;
  isSystemRole: boolean;
  isActive: boolean;
  deletionPending?: boolean;
  deletionTaskId?: EntityId | null;
};

export type SysGroupFormDependencies = {
  roles: SysGroupRoleState[];
  rolesVersion: string | null;
};

export type LifecycleDeleteResponse = {
  deleted?: boolean;
  id?: EntityId;
};

export const EMPTY_SYS_GROUP: SysGroupInput = {
  code: "",
  name: "",
  description: "",
  groupSource: "Internal",
  externalAccountName: "",
  isActive: true,
};
