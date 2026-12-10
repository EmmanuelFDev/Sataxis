import { DataGrid } from '@/shared/ui/DataGrid/DataGrid';
import { type AnyRecord } from '@/utils/display';
import { esES } from '@mui/x-data-grid/locales';
import { useEffect, useState } from 'react';
import { connectorMatches } from '../connectorModel';
import type { CatalogItem, Connector, TechnicalConnection } from '../connectorTypes';
import { useConnectorCatalogTable } from './useConnectorCatalogTable';

export function ConnectorCatalogGrid({ items, kind, selectedId, catalog, platformMap, onSelect, onOpen, onEdit, onToggleStatus, onDelete, busy = false }: {
  items: Array<Connector | TechnicalConnection>; kind: 'connectors' | 'connections'; selectedId: string; catalog: CatalogItem[];
  platformMap: Map<string, AnyRecord>; onSelect: (row: Connector | TechnicalConnection) => void; onOpen?: (row: Connector | TechnicalConnection) => void;
  onEdit?: (row: Connector | TechnicalConnection) => void; onToggleStatus?: (row: Connector | TechnicalConnection) => void; onDelete?: (row: Connector | TechnicalConnection) => void;
  busy?: boolean;
}) {
  const [pagination, setPagination] = useState({ page: 0, pageSize: 20 });
  useEffect(() => { setPagination(value => ({ ...value, page: 0 })); }, [items]);
  const { rows, columns } = useConnectorCatalogTable({ items, kind, catalog, platformMap, onSelect, onOpen, onEdit, onToggleStatus, onDelete, busy });
  const page = Math.min(pagination.page, Math.max(0, Math.ceil(rows.length / pagination.pageSize) - 1));
  return <section aria-label={kind === 'connectors' ? 'Conectores configurados' : 'Conexiones técnicas configuradas'}>
    <DataGrid rows={rows} columns={columns} sortingMode="client" paginationMode="client" paginationModel={{ ...pagination, page }}
      onPaginationModelChange={setPagination} onSortModelChange={() => setPagination(value => ({ ...value, page: 0 }))}
      onRowClick={({ row }) => onSelect(row.raw)} onRowDoubleClick={({ row }) => (onOpen ?? onSelect)(row.raw)}
      getRowClassName={({ row }) => connectorMatches(row.raw, selectedId) ? 'background-muted' : ''}
      autoHeight getRowHeight={() => 'auto'} hideFooter={false} disableColumnFilter localeText={esES.components.MuiDataGrid.defaultProps.localeText} />
  </section>;
}
