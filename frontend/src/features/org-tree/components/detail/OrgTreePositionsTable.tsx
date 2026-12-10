import { SortableColumnButton } from '@/shared/ui/DataTable/SortableHeader';
import { useCallback, useEffect, useMemo } from 'react';
import type { GridColDef } from '@mui/x-data-grid';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { UnsavedChangesNavigationContext } from '@/shared/hooks/UnsavedChangesNavigationContext';
import { FeedbackMessages } from '@/shared/components/FeedbackMessages';
import { PositionsTable } from '@/features/positions/components/PositionsTable';
import { PositionEdit } from '@/features/positions/components/PositionEdit';
import { usePositionsQuery } from '@/features/positions/hooks/usePositionsQuery';
import { listPositions } from '@/features/positions/api/positionsRepository';
import type { PositionListItem } from '@/features/positions/domain/types/positionTypes';
import { usePositionPermissions } from '@/features/positions/domain/positionPermissions';
import type { OrgTreeNode } from '../../domain/orgTreeTypes';
import { useOrgTreeCatalogModal } from '../../hooks/useOrgTreeCatalogModal';

const rowKey = (row: PositionListItem) => String(row.id);
interface OrgTreePositionsTableProps {
  node: OrgTreeNode;
  includeDescendants?: boolean;
  onTotalChange: (count: { nodeKey: string; total: number }) => void;
}
export function OrgTreePositionsTable(props: OrgTreePositionsTableProps) {
  const permissions = usePositionPermissions();
  if (!permissions.read) return <p role="status">No tenés permiso para consultar Posiciones.</p>;
  return <PositionRows {...props} canEdit={permissions.updateAttributes || permissions.addLaborRole || permissions.removeLaborRole} />;
}

function PositionRows({ node, includeDescendants = true, onTotalChange, canEdit }: OrgTreePositionsTableProps & { canEdit: boolean }) {
  const query = usePositionsQuery({ organizationScope: { type: node.sourceType, id: node.id, includeDescendants } });
  const loadItem = useCallback(async (id: PositionListItem['id'], _key?: string | null, _source?: string | null, signal?: AbortSignal) => {
    const data = await listPositions({ page: 1, pageSize: 1,
      organizationScope: { type: node.sourceType, id: node.id, includeDescendants }, entityId: id }, undefined, undefined, undefined, signal);
    return data.items[0];
  }, [node.id, node.sourceType, includeDescendants]);
  const modal = useOrgTreeCatalogModal({ node, kind: 'position', itemKey: DOMAIN_QUERIES.positions.keys.item,
    loadItem, getRowKey: rowKey });
  const contextColumns = useMemo<GridColDef<PositionListItem>[]>(() => [
    { field: 'persons', headerName: 'Personas', minWidth: 90, sortable: false,
      renderHeader: () => <SortableColumnButton label="Personas" field="persons" sort={query.sort} onSort={query.changeSort} />,
      renderCell: ({ row }) => <span className="text-primary-color text-sm font-normal">{row.organizationContext?.persons ?? 0}</span> },
  ], [query.sort, query.changeSort]);
  useEffect(() => {
    if (!query.loading && !query.error) onTotalChange({ nodeKey: includeDescendants ? node.key : `${node.key}:direct`, total: query.total });
  }, [node.key, includeDescendants, onTotalChange, query.error, query.loading, query.total]);
  return <UnsavedChangesNavigationContext.Provider value={modal.contextualGuard}>
    <FeedbackMessages messages={[{ key: 'error', variant: 'error', value: query.error instanceof Error ? query.error.message : '' }]} />
    <PositionsTable listQuery={query} actions={{ onView: row => modal.openRow(row),
      onEdit: canEdit ? row => modal.openRow(row, 'edit') : undefined }}
      showRelationshipFilters={false}
      contextColumns={contextColumns} getRowId={rowKey} manager={modal.manager}
      onSelect={row => { if (row) modal.openRow(row); }}
      onRowClick={row => { modal.openRow(row); return false; }}
      editSlot={row => <PositionEdit key={row.id} id={row.id} isEditing={modal.manager.isEditing}
        onIsEditingChange={modal.setEditing} />} />
  </UnsavedChangesNavigationContext.Provider>;
}
