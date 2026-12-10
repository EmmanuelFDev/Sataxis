import type { ListSelectorItem } from '@/shared/ui/ItemListSelector/ListSelector';
import { entityNavigationTarget } from '@/shared/navigation/entityListNavigation';
import type { SysRoleGroupState, SysUserAssignmentState } from './sysSecurityAssignmentTypes';

export function sysUserAssignmentItem(user: SysUserAssignmentState): ListSelectorItem {
  const protectedAssignment = user.isSystemAssignment || !user.canManage;
  return { id: user.id, name: user.username,
    secondaryText: [user.displayName, user.email, protectedAssignment ? 'Asignación protegida' : '', !user.isActive ? 'Inactivo' : ''].filter(Boolean).join(' · '),
    disabled: !user.isActive || protectedAssignment,
    removalDisabled: protectedAssignment,
    disabledReason: protectedAssignment ? 'Esta asignación no puede modificarse desde SATAxis.' : !user.isActive ? 'El Usuario está inactivo.' : undefined,
    navigationTargets: [entityNavigationTarget('sysUser', user.id)] };
}

export function sysRoleGroupItem(group: SysRoleGroupState): ListSelectorItem {
  return { id: group.id, name: group.name,
    secondaryText: [group.code, group.groupSource === 'ActiveDirectory' ? 'Active Directory' : 'Interno', group.isSystemAssignment ? 'Asignación obligatoria' : '', !group.isActive ? 'Inactivo' : ''].filter(Boolean).join(' · '),
    disabled: !group.isActive || group.isSystemAssignment,
    removalDisabled: group.isSystemAssignment,
    disabledReason: group.isSystemAssignment ? 'Asignación protegida.' : !group.isActive ? 'El Grupo está inactivo.' : undefined,
    navigationTargets: [entityNavigationTarget('sysGroup', group.id)] };
}
