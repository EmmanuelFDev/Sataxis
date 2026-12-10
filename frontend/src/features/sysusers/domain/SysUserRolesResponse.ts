import type { SysUserRoleState } from './sysUserTypes';

export type SysUserRolesResponse = {
  collectionVersion: string;
  items: SysUserRoleState[];
};
