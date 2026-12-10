import type { HierarchyNode, HierarchyNodeType } from './certificationHierarchy.types';

const HIERARCHY_NODE_TYPE_LABELS = {
  TechnicalPlatform: 'Plataforma técnica',
  Application: 'Aplicación',
  OrganizationUnit: 'Unidad organizativa',
  Position: 'Posición laboral',
  LaborRole: 'Rol laboral',
  Person: 'Identidad',
} satisfies Record<HierarchyNodeType, string>;

export function certificationHierarchyLevelLabel(
  node: Pick<HierarchyNode, 'type' | 'isAdditionalLaborRoleGroup'>,
) {
  if (node.type === 'LaborRole' && node.isAdditionalLaborRoleGroup) {
    return 'Grupo de roles laborales adicionales';
  }

  return HIERARCHY_NODE_TYPE_LABELS[node.type];
}
