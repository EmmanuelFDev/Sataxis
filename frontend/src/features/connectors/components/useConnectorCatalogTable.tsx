import { visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import type { GridColDef } from '@mui/x-data-grid';
import { useEffect, useRef } from 'react';
import { SortableColumnButton, type ColumnSort } from '@/shared/ui/DataTable/SortableHeader';
import { WRAP_TEXT_COLUMN } from '@/shared/ui/DataTable/wrapTextColumns';
import { DeleteButton, EditButton, ViewDetailButton } from '@/components/shared/actions/TableActions';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { DropdownListItem } from '@/components/ui/DropdownListLayout';
import { Power } from 'lucide-react';
import { canToggleConfiguredStatus, configuredStatusActionLabel } from '@/shared/status/configuredStatus';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { Pill } from '@/shared/ui/Pill/Pill';
import { StatusIndicatorPill } from '@/components/PriorityPill';
import { GovernedOperationStatusCell } from '@/shared/ui/GovernedOperationStatusPill/GovernedOperationStatusCell';
import { governedOperationStatusLabel } from '@/shared/ui/GovernedOperationStatusPill/GovernedOperationStatusPill';
import { COMPACT_DATE_COLUMN_PROPS, TableDateCell } from '@/shared/ui/DateCell/DateCell';
import { useDisplayTimeZone } from '@/services/displayTimeZone';
import { type AnyRecord } from '@/utils/display';
import type { CatalogItem, Connector, TechnicalConnection } from '../connectorTypes';
import { connectorId, connectorKey, connectorMatches, connectorMode, connectorStatus, connectorTechnicalPlatformId, inferConnectorType, modeLabel, readValue, typeLabel } from '../connectorModel';
import { hasActiveTechnicalCatalogWork } from '../governedConnectorState';

export type CatalogRow = { governance: string; id: string; raw: Connector | TechnicalConnection; name: string | null; code: string | null; type: string | null; connection: string | null; environment: string; status: string; platform: string | null; connectorCount: number | null; createdAt: string | null; updatedAt: string | null };

export function useConnectorCatalogTable({ items, kind, catalog, platformMap, onSelect, onOpen, onEdit, onToggleStatus, canToggleStatus, onDelete, busy = false, sort, onSort, selectedId, selectedItem, serverPaging = false }: {
  items: Array<Connector | TechnicalConnection>; kind: 'connectors' | 'connections'; catalog: CatalogItem[];
  platformMap: Map<string, AnyRecord>; onSelect: (row: Connector | TechnicalConnection) => void; onOpen?: (row: Connector | TechnicalConnection) => void;
  onEdit?: (row: Connector | TechnicalConnection) => void; onToggleStatus?: (row: Connector | TechnicalConnection) => void; onDelete?: (row: Connector | TechnicalConnection) => void;
  canToggleStatus?: (status: string) => boolean;
  sort?: ColumnSort | null; onSort?: (field: string) => void;
  busy?: boolean;
  selectedId?: string;
  selectedItem?: Connector | TechnicalConnection;
  serverPaging?: boolean;
}) {
  const timeZone = useDisplayTimeZone();
  const toRow = (raw: Connector | TechnicalConnection): CatalogRow => ({
    id: connectorId(raw) || connectorKey(raw), raw,
    name: readValue(raw, 'name').trim() || null, code: readValue(raw, 'code').trim() || null,
    type: readValue(raw, 'type') ? typeLabel(kind === 'connectors' ? inferConnectorType(raw) : readValue(raw, 'type'), catalog) : null,
    connection: readValue(raw, 'technicalConnectionName', 'technicalConnectionCode').trim() || null,
    environment: modeLabel(connectorMode(raw)),
    status: connectorStatus(raw),
    governance: visibleEntityOperations(raw)[0] ? governedOperationStatusLabel(visibleEntityOperations(raw)[0]) : raw.deletionPending ? 'Eliminación pendiente' : '',
    platform: (readValue(raw, 'technicalPlatformName') || readValue(platformMap.get(connectorTechnicalPlatformId(raw)) ?? {}, 'name')).trim() || null,
    connectorCount: Number.isFinite(raw.connectorCount) ? Number(raw.connectorCount) : null,
    createdAt: raw.createdAt || null, updatedAt: raw.updatedAt || null,
  });
  const rows = items.map(toRow);
  const currentSelectedRow = selectedId && selectedItem && connectorMatches(selectedItem, selectedId)
    ? toRow(selectedItem)
    : rows.find(row => row.id === selectedId) ?? null;
  // Sólo sostiene la presentación del borrador; la disponibilidad y la versión las decide el editor.
  const lastSelectedRow = useRef<CatalogRow | null>(null);
  useEffect(() => {
    if (currentSelectedRow) lastSelectedRow.current = currentSelectedRow;
    else if (lastSelectedRow.current?.id !== selectedId) lastSelectedRow.current = null;
  }, [currentSelectedRow, selectedId]);
  const selectedRow = currentSelectedRow
    ?? (lastSelectedRow.current?.id === selectedId ? lastSelectedRow.current : null);
  const columns: GridColDef<CatalogRow>[] = [
    {
      field: 'name', headerName: 'Nombre', minWidth: 250, flex: 1.25,
      renderCell: ({ row }: { row: CatalogRow }) => <CellTextStack
        primary={row.name || (kind === 'connectors' ? 'Conector sin nombre' : 'Conexión sin nombre')}
        secondary={row.code || 'Sin código'} />
    },
    {
      field: 'type', headerName: 'Tipo', minWidth: 160, flex: 0.8,
      renderCell: ({ row }: { row: CatalogRow }) => <span className="text-sm font-normal text-primary-color truncate">{row.type || '—'}</span>
    },
    {
      field: 'platform', headerName: 'Plataforma Técnica', minWidth: 180, flex: 1,
      renderCell: ({ row }: { row: CatalogRow }) => <span className="text-sm font-normal text-primary-color truncate">{row.platform || 'Plataforma no disponible'}</span>
    },
    ...(kind === 'connectors' ? [
      {
        field: 'connection', headerName: 'Conexión', minWidth: 190, flex: 1.05,
        renderCell: ({ row }: { row: CatalogRow }) => <span className="text-sm font-normal text-primary-color truncate">{row.connection || 'Conexión técnica no disponible'}</span>
      },
      {
        field: 'environment', headerName: 'Ambiente', minWidth: 120, flex: 0.65,
        renderCell: ({ row }: { row: CatalogRow }) => <span className="text-sm font-normal text-primary-color truncate">{row.environment || '—'}</span>
      },
    ] : [{
      field: 'connectorCount', headerName: 'Cant. Conectores', minWidth: 130, type: 'number' as const,
      renderCell: ({ row }: { row: CatalogRow }) =>
        <Pill variant="slate" size="xs" className="text-sm font-normal text-primary-color">
          {row.connectorCount ? `${row.connectorCount} ${row.connectorCount === 1 ? 'conector' : 'conectores'} ` : 'No hay conectores'}
        </Pill>
    }]),
    ...(['createdAt', 'updatedAt'] as const).map(field => ({
      field, headerName: field === 'createdAt' ? 'Fecha creación' : 'Fecha modificación', ...COMPACT_DATE_COLUMN_PROPS,
      valueGetter: (_value: unknown, row: CatalogRow) => row[field] && Number.isFinite(Date.parse(row[field])) ? Date.parse(row[field]) : null,
      renderCell: ({ row }: { row: CatalogRow }) => <TableDateCell value={row[field]} fallback="-" timeZoneIanaId={timeZone} />,
    })),
    {
      ...WRAP_TEXT_COLUMN,
      field: 'governance', headerName: 'Tareas pendientes', minWidth: 235, flex: 0,
      renderCell: ({ row }: { row: CatalogRow }) => visibleEntityOperations(row.raw)[0]
        ? <GovernedOperationStatusCell operations={visibleEntityOperations(row.raw)} />
        : row.raw.deletionPending ? <Pill variant="amber">Eliminación pendiente</Pill> : null
    },
    {
      field: 'status', headerName: 'Estado', minWidth: 150, width: 150, flex: 0,
      renderCell: ({ row }: { row: CatalogRow }) => <StatusIndicatorPill value={row.status === 'Active' ? 'Activo' : row.status === 'Inactive' ? 'Inactivo' : row.status} minimal={false} />
    },
    {
      field: 'actions', headerName: '', width: 72, flex: 0, sortable: false, renderCell: ({ row }: { row: CatalogRow }) => <div className="flex flex-wrap items-center gap-2">
        <TableButtonDropdown headerMode="none" buttons={[
          <ViewDetailButton key="view" label="Ver configuración" onClick={() => (onOpen ?? onSelect)(row.raw)} />,
          onEdit && <EditButton key="edit" onClick={() => onEdit(row.raw)} disabled={busy || hasActiveTechnicalCatalogWork(row.raw)} />,
          onToggleStatus && (canToggleStatus?.(row.status) ?? true) && <DropdownListItem
            key="status"
            icon={<Power className="h-4 w-4" />}
            label={configuredStatusActionLabel(row.status)}
            isDisabled={busy || hasActiveTechnicalCatalogWork(row.raw) || !canToggleConfiguredStatus(row.status)}
            onClick={() => onToggleStatus(row.raw)}
          />,
          onDelete && <DeleteButton key="delete" label="Eliminar" onClick={() => onDelete(row.raw)} disabled={busy || hasActiveTechnicalCatalogWork(row.raw)} />,
        ].filter(Boolean)} />
      </div>
    },
  ].map((column: GridColDef<CatalogRow>) => ({
    ...column,
    ...(onSort && column.sortable !== false ? {
      renderHeader: () => <SortableColumnButton label={column.headerName ?? column.field} field={column.field} sort={sort} onSort={onSort} />,
    } : {}),
    getSortComparator: direction => (left: unknown, right: unknown, a: { id: string | number }, b: { id: string | number }) =>
      compareCatalogValues(left, right, direction === 'desc' ? 'desc' : 'asc') || String(a.id).localeCompare(String(b.id)),
  }));
  const sortedRows = sort && !serverPaging ? [...rows].sort((a, b) => {
    const value = (row: CatalogRow) => {
      const field = sort.field as keyof CatalogRow;
      return field === 'createdAt' || field === 'updatedAt'
        ? row[field] && Number.isFinite(Date.parse(row[field])) ? Date.parse(row[field]) : null
        : row[field];
    };
    return compareCatalogValues(value(a), value(b), sort.direction) || (a.name ?? '').localeCompare(b.name ?? '', 'es') || a.id.localeCompare(b.id);
  }) : rows;
  return { rows: sortedRows, columns, timeZone, selectedRow };
}

function compareCatalogValues(left: unknown, right: unknown, direction: 'asc' | 'desc') {
  const missing = (value: unknown) => value == null || value === '' || (typeof value === 'number' && !Number.isFinite(value));
  if (missing(left) !== missing(right)) return missing(left) ? 1 : -1;
  const comparison = missing(left) ? 0 : typeof left === 'number' && typeof right === 'number' ? left - right
    : String(left).localeCompare(String(right), 'es-AR', { sensitivity: 'base', numeric: false });
  return comparison * (direction === 'desc' ? -1 : 1);
}
