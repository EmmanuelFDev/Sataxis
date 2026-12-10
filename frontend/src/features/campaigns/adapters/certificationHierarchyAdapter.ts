import type {
  CertificationHierarchyRemoteNode,
  HierarchyNode,
} from '../domain/certificationHierarchy.types';

/**
 * Normaliza un DTO remoto de nodo jerárquico al modelo de dominio.
 */
export function toHierarchyNode(
  remoteNode: CertificationHierarchyRemoteNode,
  parentKey: string | null = null,
  depth = 0,
): HierarchyNode {
  return {
    key: remoteNode.key,
    parentKey,
    type: remoteNode.type,
    code: remoteNode.code,
    name: remoteNode.name,
    isAdditionalLaborRoleGroup: remoteNode.isAdditionalLaborRoleGroup,
    statistics: {
      ...remoteNode.statistics,
    },
    hasChildren: Boolean(
      remoteNode.hasChildren ??
      (remoteNode as any).HasChildren ??
      ((remoteNode as any).children && (remoteNode as any).children.length > 0) ??
      (remoteNode.type !== 'Person')
    ),
    depth,
    person: remoteNode.person
      ? {
        id: remoteNode.person.id,
        employeeNumber: remoteNode.person.employeeNumber,
        accounts: [...remoteNode.person.accounts],
        state: remoteNode.person.state,
      }
      : undefined,
  };
}

/**
 * Normaliza una lista de DTOs remotos a nodos de dominio.
 */
export function toHierarchyNodes(
  remoteNodes: CertificationHierarchyRemoteNode[],
  parentKey: string | null = null,
  depth = 0,
): HierarchyNode[] {
  return remoteNodes.map(node => toHierarchyNode(node, parentKey, depth));
}
