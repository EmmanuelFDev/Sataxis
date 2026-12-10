import { useMemo } from 'react';
import type { GridColDef } from '@mui/x-data-grid';
import { Eye } from 'lucide-react';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import type { SplitLayoutProps } from '@/shared/ui/SplitLayout/types';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { SortableColumnButton } from '@/shared/ui/DataTable/SortableHeader';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { GovernedOperationStatusCell } from '@/shared/ui/GovernedOperationStatusPill/GovernedOperationStatusCell';
import { StatusIndicatorPill } from '@/components/PriorityPill';
import { useSystemTimeZone } from '@/services/systemTimeZone';
import type { PersonAgileRoleAssignmentItem } from '@/features/persons/agile/domain/personAgileAssignment.types';
import type { useOrganizationAgileAssignmentsQuery } from '../hooks/useOrganizationAgileAssignmentsQuery';
import { agileAssignmentDetails, agileAssignmentEffectiveDetails } from '../domain/agileAssignmentPresentation';
import { agileAssignmentDisplayStatus } from '../domain/agileAssignmentDisplayStatus';
interface Props extends Pick<SplitLayoutProps<PersonAgileRoleAssignmentItem>, 'manager' | 'editSlot'> {
  query: ReturnType<typeof useOrganizationAgileAssignmentsQuery>;
  onView: (row: PersonAgileRoleAssignmentItem) => void;
}
export function AgileAssignmentsTable({ query, onView, manager, editSlot }: Props) {
  const { data: timeZone } = useSystemTimeZone();
  const columns = useMemo<GridColDef<PersonAgileRoleAssignmentItem>[]>(() => [
    { field: 'person', headerName: 'Persona', minWidth: 200, flex: 1.3, sortable: false,
      renderHeader: () => <SortableColumnButton label="Persona" field="person" sort={query.sort} onSort={query.changeSort} />,
      renderCell: ({ row }) => <CellTextStack primary={row.personName} secondary={row.employeeNumber} /> },
    { field: 'agileRole', headerName: 'Rol Agile', minWidth: 170, flex: 1, sortable: false,
      renderHeader: () => <SortableColumnButton label="Rol Agile" field="agileRole" sort={query.sort} onSort={query.changeSort} />,
      renderCell: ({ row }) => <CellTextStack primary={row.agileRoleName} secondary={row.agileRoleCode} /> },
    { field: 'structure', headerName: 'Estructura', minWidth: 190, flex: 1, sortable: false,
      renderHeader: () => <SortableColumnButton label="Estructura" field="structure" sort={query.sort} onSort={query.changeSort} />,
      renderCell: ({ row }) => <CellTextStack primary={row.structureName} secondary={row.structureType} /> },
    { field: 'validFrom', headerName: 'Vigencia', minWidth: 260, flex: 1, sortable: false,
      renderHeader: () => <SortableColumnButton label="Vigencia" field="validFrom" sort={query.sort} onSort={query.changeSort} />,
      renderCell: ({ row }) => <CellTextStack primary={agileAssignmentDetails(row, timeZone?.ianaId) || '—'}
        secondary={agileAssignmentEffectiveDetails(row, timeZone?.ianaId)} /> },
    { field: 'status', headerName: 'Estado', width: 110, sortable: false,
      renderHeader: () => <SortableColumnButton label="Estado" field="status" sort={query.sort} onSort={query.changeSort} />,
      renderCell: ({ row }) => <StatusIndicatorPill value={agileAssignmentDisplayStatus(row)} minimal={false} /> },
    { field: 'governance', headerName: 'Tareas pendientes', minWidth: 230, flex: 1, sortable: false,
      renderCell: ({ row }) => <GovernedOperationStatusCell operations={row.governedOperations} /> },
    { field: 'actions', headerName: '', width: 48, sortable: false,
      renderCell: ({ row }) => <TableButtonDropdown headerMode="none" buttons={[
        <DropdownListItem key="person" label="Ver Identidad" icon={<Eye size={16} />} onClick={() => onView(row)} />,
      ]} /> },
  ], [onView, query.sort, query.changeSort, timeZone?.ianaId]);
  return <SplitLayout<PersonAgileRoleAssignmentItem> rows={query.items} columns={columns} getRowId={row => row.id}
    getItemTitle={row => `${row.personName} · ${row.agileRoleName} · ${row.structureName}`} manager={manager}
    onSelect={row => { if (row) onView(row); }} onRowClick={row => { onView(row); return false; }} editSlot={editSlot}
    total={query.total} page={query.page} pageSize={query.pageSize} loading={query.loading}
    onPageChange={(page, size) => { query.setPage(page); query.setPageSize(size); }}
    layoutMode="modal" modalHeight="standard" modalWidth="wide" expandedMaxWidth="wide" hasTabs
    paginationMode="normal" showColumnHeaders showListHeader={false}
    entitySingular="Asignación Agile" entityPlural="Asignaciones Agile"
    searchSlot={<SearchInput value={query.search} onSearchChange={query.setSearch} placeholder="Buscar persona o Rol Agile..." />}
    actionsSlot={<RefreshButton onRefresh={async () => { await query.refresh(); }} loading={query.loading} />} />;
}
