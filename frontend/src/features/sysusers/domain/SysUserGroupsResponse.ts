import type { SysUserGroupState } from './sysUserTypes';

export type SysUserGroupsResponse = {
  collectionVersion: string;
  items: SysUserGroupState[];
};
