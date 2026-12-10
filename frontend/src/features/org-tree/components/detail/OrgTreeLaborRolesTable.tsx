import { SortableColumnButton } from '@/shared/ui/DataTable/SortableHeader';
import { useCallback, useEffect, useMemo } from 'react';
import type { GridColDef } from '@mui/x-data-grid';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { UnsavedChangesNavigationContext } from '@/shared/hooks/UnsavedChangesNavigationContext';
import { FeedbackMessages } from '@/shared/components/FeedbackMessages';
import { LaborRolesTable } from '@/features/labor-roles/components/LaborRolesTable';
import { LaborRoleEdit } from '@/features/labor-roles/components/LaborRoleEdit';
import { useLaborRolesQuery } from '@/features/labor-roles/hooks/useLaborRolesQuery';
import { listLaborRoles } from '@/features/labor-roles/api/laborRolesRepository';
import type { LaborRoleListItem } from '@/features/labor-roles/domain/laborRoleTypes';
import type { OrgTreeNode } from '../../domain/orgTreeTypes';
import { useOrgTreeCatalogModal } from '../../hooks/useOrgTreeCatalogModal';
import { useResourcePermission } from '@/features/auth/AuthContext';

const rowKey = (row: LaborRoleListItem) => `${row.id}:${row.organizationSource ?? ''}`;
const source = (row: LaborRoleListItem) => row.organizationSource;
interface OrgTreeLaborRolesTableProps {
  node: OrgTreeNode;
  includeDescendants?: boolean;
  onTotalChange: (count: { nodeKey: string; total: number }) => void;
}
export function OrgTreeLaborRolesTable({ node, includeDescendants = true, onTotalChange }: OrgTreeLaborRolesTableProps) {
  const canUpdate = useResourcePermission('LaborRole.UpdateAttributes');
  const canEditComposition = useResourcePermission('LaborRole.ChangeTechnicalComposition');
  const canEdit = canUpdate || canEditComposition;
  const query = useLaborRolesQuery({ organizationScope: { type: node.sourceType, id: node.id, includeDescendants } });
  const loadItem = useCallback(async (id: LaborRoleListItem['id'], _key?: string | null, origin?: string | null, signal?: AbortSignal) => {
    const data = await listLaborRoles({ page: 1, pageSize: 1, entityId: id, source: origin ?? undefined,
      organizationScope: { type: node.sourceType, id: node.id, includeDescendants } }, undefined, undefined, undefined, signal);
    return data.items[0];
  }, [node.id, node.sourceType, includeDescendants]);
  const modal = useOrgTreeCatalogModal({ node, kind: 'laborRole', itemKey: DOMAIN_QUERIES.laborRoles.keys.item,
    loadItem, getRowKey: rowKey, getSource: source, canEdit });
  const contextColumns = useMemo<GridColDef<LaborRoleListItem>[]>(() => [{ field: 'source', headerName: 'Origen', sortable: false,
    renderHeader: () => <SortableColumnButton label="Origen" field="source" sort={query.sort} onSort={query.changeSort} />, minWidth: 190, flex: 1,
    renderCell: ({ row }) => <span className="text-primary-color text-sm font-normal">{row.organizationSource}</span> }], [query.sort, query.changeSort]);
  useEffect(() => {
    if (!query.loading && !query.error) onTotalChange({ nodeKey: includeDescendants ? node.key : `${node.key}:direct`, total: query.total });
  }, [node.key, includeDescendants, onTotalChange, query.error, query.loading, query.total]);
  return <UnsavedChangesNavigationContext.Provider value={modal.contextualGuard}>
    <FeedbackMessages messages={[{ key: 'error', variant: 'error', value: query.error instanceof Error ? query.error.message : '' }]} />
    <LaborRolesTable listQuery={query} actions={{ onView: row => modal.openRow(row),
      onEdit: canEdit ? row => modal.openRow(row, 'edit') : undefined }}
      contextColumns={contextColumns} getRowId={rowKey} manager={modal.manager}
      getItemTitle={row => `${row.name} · ${row.organizationSource}`}
      onSelect={row => { if (row) modal.openRow(row); }}
      onRowClick={row => { modal.openRow(row); return false; }}
      editSlot={row => <LaborRoleEdit key={row.id} id={row.id} isEditing={modal.manager.isEditing}
        onIsEditingChange={modal.setEditing} />} />
  </UnsavedChangesNavigationContext.Provider>;
}
