import type { GovernedModelTaskResult } from '@/shared/governed-operations/governedModelChangeFeedback';
import type { EntityId } from "@/shared/entityId";
import type { GovernedOperationSummary } from "@/shared/governed-operations/governedOperationSchema";

export type SysUserType = "Internal" | "ExternalAd";

export type SysUserInput = {
  username: string;
  email: string;
  displayName: string;
  userType: SysUserType;
  isActive: boolean;
  personId: EntityId | null;
};

export type SysUserAssignedRole = {
  id: EntityId;
  code: string;
  name: string;
  isSystemRole: boolean;
  isActive: boolean;
  isSystemAssignment: boolean;
};

export type SysUser = SysUserInput & {
  creationPending?: boolean;
  governedTask?: GovernedModelTaskResult | null;
  id: EntityId;
  rowVersion: string;
  authenticationSource: string;
  isBootstrapUser: boolean;
  deletionPending: boolean;
  deletionTaskId: EntityId | null;
  assignedRoles: SysUserAssignedRole[];
  assignedGroups: SysUserGroupState[];
  sysGroupIds: EntityId[];
  sysRoleIds: EntityId[];
  sysGroupCollectionVersion: string;
  sysRoleCollectionVersion: string;
  governedOperations?: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
};

// La contraseña sólo pertenece al comando de guardado, nunca a la respuesta ni al borrador de la ficha.
export type SaveSysUserInput = SysUserInput & { password?: string; passwordConfirmation?: string; sysGroupIds?: EntityId[]; sysRoleIds?: EntityId[]; operationReason?: string | null };

export type SaveSysUserDefinitionInput = SaveSysUserInput & { sysGroupIds: EntityId[]; sysRoleIds: EntityId[] };

export type SysUserFormState = SysUserInput & {
  operationReason: string;
  password: string;
  passwordConfirmation: string;
  resetPassword: boolean;
  sysGroupIds: EntityId[];
  sysRoleIds: EntityId[];
};

export type SystemPasswordPolicy = {
  minimumLength: number;
  maximumLength: number;
  requiresUppercase: boolean;
  requiresLowercase: boolean;
  requiresDigit: boolean;
  requiresNonAlphanumeric: boolean;
};

export type SysGroupResponse = {
  id: EntityId;
  code: string;
  name: string;
  description: string;
  groupSource: string;
  externalAccountName: string;
  isActive: boolean;
  isSystemGroup: boolean;
  deletionPending?: boolean;
  deletionTaskId?: EntityId | null;
};

export type SysUserGroupState = {
  id: EntityId;
  code: string;
  name: string;
  description: string;
  groupSource: string;
  externalAccountName: string;
  groupIsActive: boolean;
  assigned: boolean;
  source: string;
  canManage: boolean;
};

export type SysUserRoleState = {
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

export type LifecycleDeleteResponse = {
  deleted?: boolean;
  id?: EntityId;
};

export type PersonResponse = {
  id: EntityId;
  employeeNumber: string;
  firstName: string;
  lastName: string;
  visibleName: string;
  fullName: string;
  email: string;
  employmentStatus: string;
};

export type SysUserFormDependencies = {
  groups: SysUserGroupState[];
  roles: SysUserRoleState[];
  groupsVersion: string | null;
  rolesVersion: string | null;
  selectedPersonLabel: string;
  selectedPerson: PersonResponse | null;
  passwordPolicy: SystemPasswordPolicy;
};

export const EMPTY_SYS_USER: SysUserInput = {
  username: "",
  email: "",
  displayName: "",
  userType: "Internal",
  isActive: true,
  personId: null,
};
