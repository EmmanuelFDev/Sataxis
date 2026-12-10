import { useCallback, useEffect, useMemo } from 'react';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { UnsavedChangesNavigationContext } from '@/shared/hooks/UnsavedChangesNavigationContext';
import { FeedbackMessages } from '@/shared/components/FeedbackMessages';
import { AgileAssignmentsTable } from '@/features/agile-governance/assignments/components/AgileAssignmentsTable';
import { useOrganizationAgileAssignmentsQuery } from '@/features/agile-governance/assignments/hooks/useOrganizationAgileAssignmentsQuery';
import { getOrganizationAgileAssignments } from '@/features/agile-governance/assignments/api/agilePersonAssignmentsRepository';
import type { PersonAgileRoleAssignmentItem } from '@/features/persons/agile/domain/personAgileAssignment.types';
import { PersonEdit } from '@/features/persons/form/components/PersonEdit';
import type { EntityId } from '@/shared/entityId';
import type { OrgTreeNode } from '../../domain/orgTreeTypes';
import { useOrgTreeCatalogModal } from '../../hooks/useOrgTreeCatalogModal';
export function OrgTreeAgileAssignmentsTable({ node, includeDescendants = true, onTotalChange }: {
  node: OrgTreeNode; includeDescendants?: boolean; onTotalChange: (count: { nodeKey: string; total: number }) => void;
}) {
  const organizationScope = useMemo(() => ({ type: node.sourceType, id: node.id, includeDescendants }), [node.sourceType, node.id, includeDescendants]);
  const query = useOrganizationAgileAssignmentsQuery(organizationScope);
  const loadItem = useCallback(async (id: EntityId) => (await getOrganizationAgileAssignments({ organizationScope,
    entityId: id, page: 1, pageSize: 1, search: '', sort: { field: 'person', direction: 'asc' } })).items[0], [organizationScope]);
  const getRowKey = useCallback((row: PersonAgileRoleAssignmentItem) => row.id, []);
  const modal = useOrgTreeCatalogModal({ node, kind: 'agileAssignment', itemKey: DOMAIN_QUERIES.personAgileRoleAssignments.keys.item,
    loadItem, getRowKey });
  useEffect(() => {
    if (query.success) onTotalChange({ nodeKey: includeDescendants ? node.key : `${node.key}:direct`, total: query.total });
  }, [node.key, includeDescendants, query.success, query.total, onTotalChange]);
  return <UnsavedChangesNavigationContext.Provider value={modal.contextualGuard}>
    <FeedbackMessages messages={[{ key: "error", variant: "error", value: query.error ? "No se pudieron cargar las asignaciones Agile." : "" }]} />
    <AgileAssignmentsTable query={query} manager={modal.manager} onView={row => modal.openRow(row)}
      editSlot={item => <PersonEdit key={item.personId} id={item.personId} isEditing={modal.manager.isEditing}
        preserveEditingModeOnClose onIsEditingChange={modal.setEditing} />} />
  </UnsavedChangesNavigationContext.Provider>;
}
