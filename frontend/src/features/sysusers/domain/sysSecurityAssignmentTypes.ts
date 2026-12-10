import type { EntityId } from '@/shared/entityId';

export interface SysUserAssignmentState {
  id: EntityId;
  username: string;
  displayName: string;
  email: string;
  isActive: boolean;
  isSystemAssignment: boolean;
  source: string;
  canManage: boolean;
}

export interface SysRoleGroupState {
  id: EntityId;
  code: string;
  name: string;
  description: string;
  groupSource: string;
  isActive: boolean;
  isSystemAssignment: boolean;
}
