import { StatusIndicatorPill } from '@/components/PriorityPill';
import { ViewDetailButton } from '@/components/shared/actions/TableActions';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { Pill } from '@/shared/ui/Pill/Pill';
import { GovernedOperationStatusCell } from '@/shared/ui/GovernedOperationStatusPill/GovernedOperationStatusCell';
import { SplitLayoutContext } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import type { GridColDef } from '@mui/x-data-grid';
import { ExternalLink } from 'lucide-react';
import { useContext } from 'react';
import type { OrgTreeNode } from '../../domain/orgTreeTypes';

export interface OrgTreeRowActionsCellProps {
  node: OrgTreeNode;
  onOpen?: (node: OrgTreeNode) => void;
  onOpenCatalog?: (node: OrgTreeNode) => void;
}

function OrgTreeGovernedOperation({ node }: { node: OrgTreeNode }) {
  return <GovernedOperationStatusCell operations={node.pendingOperations ?? node.governedOperations} />;
}

export function OrgTreeRowActionsCell({ node, onOpen, onOpenCatalog }: OrgTreeRowActionsCellProps) {
  const splitLayout = useContext(SplitLayoutContext);

  const handleOpen = () => {
    // TableButtonDropdown cierra el menú al recibir el clic de la acción.
    // El contenedor de la celda ya evita que se seleccione también la fila.
    splitLayout?.setIsListExpanded?.(false);
    splitLayout?.setIsNavigatedView?.(true);
    onOpen?.(node);
  };

  return (
    <div onClick={(e) => e.stopPropagation()}>
      <TableButtonDropdown
        headerMode="none"
        buttons={[
          <ViewDetailButton
            key="open"
            label="Abrir ficha"
            onClick={handleOpen}
          />,
          node.sourceType === 'organizationUnit' && onOpenCatalog ? (
            <DropdownListItem
              key="catalog"
              icon={<ExternalLink className="size-4" />}
              label="Ir al catálogo"
              onClick={() => onOpenCatalog(node)}
            />
          ) : null,
        ].filter(Boolean)}
      />
    </div>
  );
}

export function getOrgTreeColumns(
  onOpen?: (node: OrgTreeNode) => void,
  onOpenCatalog?: (node: OrgTreeNode) => void,
): GridColDef<OrgTreeNode>[] {
  return [
    {
      field: 'name',
      headerName: 'Nombre',
      flex: 1,
      minWidth: 0,
      renderCell: (params) => {
        const row = params.row;
        return (
          <div className="flex items-center justify-between gap-2 min-w-0 w-full overflow-hidden">
            <CellTextStack
              primary={row.name}
              secondary={row.code ? `${row.code} • ${row.type}` : row.type}
            />
            <OrgTreeGovernedOperation node={row} />
          </div>
        );
      },
    },
    {
      field: 'actions',
      headerName: '',
      sortable: false,
      minWidth: 50,
      width: 50,
      flex: 0,
      filterable: false,
      disableColumnMenu: true,
      align: 'right',
      headerAlign: 'right',
      renderCell: (params) => (
        <OrgTreeRowActionsCell node={params.row} onOpen={onOpen} onOpenCatalog={onOpenCatalog} />
      ),
    },
  ];
}

export const orgTreeColumns: GridColDef<OrgTreeNode>[] = getOrgTreeColumns();

export function getOrgTreeExpandedColumns(
  onOpen?: (node: OrgTreeNode) => void,
  onOpenCatalog?: (node: OrgTreeNode) => void,
): GridColDef<OrgTreeNode>[] {
  return [
    {
      field: 'name',
      headerName: 'Nombre',
      flex: 1,
      minWidth: 260,
      renderCell: (params) => {
        const row = params.row;
        return (
          <div className="flex items-center gap-4 min-w-0 w-full h-full overflow-hidden">
            <CellTextStack
              primary={row.name}
              secondary={row.code ? `${row.code} • ${row.type}` : row.type}
            />
            <OrgTreeGovernedOperation node={row} />
          </div>
        );
      },
    },
    {
      field: 'type',
      headerName: 'Tipo',
      flex: 1,
      minWidth: 120,
      renderCell: (params) => (
        <span className="text-primary-color text-normal font-normal text-sm">{params.value || '—'}</span>
      ),
    },
    {
      field: 'code',
      headerName: 'Código',
      flex: 1,
      minWidth: 110,
      renderCell: (params) => (
        <span className="text-xs text-secondary-color text-normal font-normal truncate">
          {params.value || '—'}
        </span>
      ),
    },
    {
      field: 'personCount',
      headerName: 'Cant. Identidades',
      flex: 1,
      minWidth: 150,
      headerAlign: 'center',
      align: 'center',
      renderCell: (params) => (
        <div className="text-primary-color text-normal font-normal text-sm">
          <Pill variant="slate" size="sm">
            {params.value == 0 ? 'Ninguna' : params.value}
          </Pill>
        </div>
      ),
    },
    {
      field: 'status',
      headerName: 'Estado',
      flex: 1,
      minWidth: 150,
      headerAlign: 'center',
      align: 'center',
      renderCell: (params) => (
        <StatusIndicatorPill
          value={params.value === 'Active' || params.value === 'Activo' ? 'Activo' : 'Inactivo'}
        />
      ),
    },
    {
      field: 'actions',
      headerName: '',
      sortable: false,
      minWidth: 50,
      width: 50,
      flex: 0,
      filterable: false,
      disableColumnMenu: true,
      align: 'center',
      headerAlign: 'center',
      renderCell: (params) => (
        <OrgTreeRowActionsCell node={params.row} onOpen={onOpen} onOpenCatalog={onOpenCatalog} />
      ),
    },
  ];
}

export const orgTreeExpandedColumns: GridColDef<OrgTreeNode>[] = getOrgTreeExpandedColumns();
