import { useCallback, useEffect, useMemo } from 'react';
import type { GridColDef } from '@mui/x-data-grid';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { UnsavedChangesNavigationContext } from '@/shared/hooks/UnsavedChangesNavigationContext';
import { SortableColumnButton } from '@/shared/ui/DataTable/SortableHeader';
import { TechnicalAccessTable } from '@/features/functional-access/components/TechnicalAccessTable';
import { FunctionalAccessDetailPane } from '@/features/functional-access/components/FunctionalAccessDetailPane';
import { useFunctionalAccessCatalog } from '@/features/functional-access/hooks/useFunctionalAccessCatalog';
import { useTechnicalAccessTableQuery } from '@/features/functional-access/hooks/useTechnicalAccessTableQuery';
import { getTechnicalAccessTable } from '@/features/catalog/technicalAccessTableRepository';
import type { TechnicalAccessTableItem } from '@/features/catalog/technicalAccessTableTypes';
import type { EntityId } from '@/shared/entityId';
import type { OrgTreeNode } from '../../domain/orgTreeTypes';
import { useOrgTreeCatalogModal } from '../../hooks/useOrgTreeCatalogModal';

export function OrgTreeTechnicalAccessTable({ node, isRole, includeDescendants = true, onTotalChange }: {
  node: OrgTreeNode; isRole: boolean; includeDescendants?: boolean; onTotalChange: (count: { nodeKey: string; total: number }) => void;
}) {
  const organizationScope = useMemo(() => ({ type: node.sourceType, id: node.id, includeDescendants }), [node.sourceType, node.id, includeDescendants]);
  const kind = isRole ? 'technicalRole' : 'technicalPermission';
  const table = useTechnicalAccessTableQuery(kind, { organizationScope });
  const loadItem = useCallback(async (id: EntityId, _rowKey: string | null | undefined, source: string | null | undefined, signal?: AbortSignal) => {
    const page = await getTechnicalAccessTable({ kind, organizationScope, entityId: id, source: source ?? undefined,
      page: 1, pageSize: 1, search: '', status: 'All', sort: { field: 'name', direction: 'asc' } }, signal);
    return page.items[0];
  }, [kind, organizationScope]);
  const rowKey = useCallback((row: TechnicalAccessTableItem) => `${row.id}:${row.organizationSource ?? ''}`, []);
  const source = useCallback((row: TechnicalAccessTableItem) => row.organizationSource, []);
  const modal = useOrgTreeCatalogModal({ node, kind, itemKey: (isRole ? DOMAIN_QUERIES.technicalRoles : DOMAIN_QUERIES.technicalPermissions).keys.item,
    loadItem, getRowKey: rowKey, getSource: source });
  useEffect(() => {
    if (table.catalogSuccess) onTotalChange({ nodeKey: includeDescendants ? node.key : `${node.key}:direct`, total: table.catalog.total });
  }, [node.key, includeDescendants, table.catalogSuccess, table.catalog.total, onTotalChange]);
  const contextColumns = useMemo<GridColDef<TechnicalAccessTableItem>[]>(() => [{
    field: 'source', headerName: 'Origen', minWidth: 180, flex: 1, sortable: false,
    renderHeader: () => <SortableColumnButton label="Origen" field="source" sort={table.sort} onSort={table.changeSort} />,
    renderCell: ({ row }) => <span className="text-primary-color text-sm font-normal">{row.organizationSource || '—'}</span>,
  }], [table.sort, table.changeSort]);
  return <UnsavedChangesNavigationContext.Provider value={modal.contextualGuard}>
    <OrgTreeTechnicalAccessContents table={table} modal={modal} isRole={isRole} rowKey={rowKey} contextColumns={contextColumns} />
  </UnsavedChangesNavigationContext.Provider>;
}

function OrgTreeTechnicalAccessContents({ table, modal, isRole, rowKey, contextColumns }: {
  table: ReturnType<typeof useTechnicalAccessTableQuery>;
  modal: ReturnType<typeof useOrgTreeCatalogModal<TechnicalAccessTableItem>>;
  isRole: boolean;
  rowKey: (row: TechnicalAccessTableItem) => string;
  contextColumns: GridColDef<TechnicalAccessTableItem>[];
}) {
  const { manager } = modal;
  const access = useFunctionalAccessCatalog(isRole ? 'technicalroles' : 'technicalpermissions', {
    catalogEnabled: false, isEditing: manager.isEditing, onIsEditingChange: modal.setEditing,
    onSaved: table.refresh,
  });
  useEffect(() => {
    if (manager.selectedId) void access.open({ id: manager.selectedId });
    else access.clearSelection();
  }, [manager.selectedId]);
  return <TechnicalAccessTable table={table} isRole={isRole} manager={manager} getRowId={rowKey} contextColumns={contextColumns}
    getItemTitle={row => `${row.name} · ${row.organizationSource}`}
    onSelect={row => { if (row) modal.openRow(row); }} onRowClick={row => { modal.openRow(row); return false; }}
    actions={{ onView: row => modal.openRow(row), onEdit: row => modal.openRow(row, 'edit'),
      busy: access.saving, isBlocked: row => access.selectedId === row.id && access.definitionBlocked }}
    editSlot={item => <FunctionalAccessDetailPane key={item.id} controller={access} item={item}
      onClose={() => void manager.closeModal(true)} />} />;
}
