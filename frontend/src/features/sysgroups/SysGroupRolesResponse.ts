import type { GovernedModelTaskResult } from '@/shared/governed-operations/governedModelChangeFeedback';
import type { SysGroupRoleState } from './sysGroupTypes';

export type SysGroupRolesResponse = {
  governedTask?: GovernedModelTaskResult | null;
  collectionVersion: string;
  items: SysGroupRoleState[];
};
