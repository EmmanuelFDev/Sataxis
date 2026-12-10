import type { GridColDef } from '@mui/x-data-grid';
import { DataGrid } from '@/shared/ui/DataGrid/DataGrid';
import { WRAP_TEXT_COLUMN } from '@/shared/ui/DataTable/wrapTextColumns';
import type { ChangeReviewContext, ChangeReviewField } from './changeReview';
import { ChangeValue } from './ChangeValue';
import { ExpandableText } from '@/shared/ui/ExpandableContent/ExpandableContent';

type ChangeReviewRow = ChangeReviewField & { id: number; value: string };

const comparisonColumns: GridColDef<ChangeReviewRow>[] = [
  { ...WRAP_TEXT_COLUMN, field: 'field', headerName: 'Campo', flex: 0.7, sortable: false,
    renderCell: ({ row }) => <span className="text-sm font-normal text-primary-color">{row.field}</span> },
  { ...WRAP_TEXT_COLUMN, field: 'before', headerName: 'Antes', flex: 1, sortable: false,
    renderCell: ({ row }) => <ChangeValue value={row.before} valueType={row.valueType} presentation={row.beforeValue}
      opposite={row.afterValue} side="before" label={`${row.field}, Antes`} /> },
  { ...WRAP_TEXT_COLUMN, field: 'after', headerName: 'Después', flex: 1.3, sortable: false,
    renderCell: ({ row }) => <ChangeValue value={row.after} valueType={row.valueType} presentation={row.afterValue}
      opposite={row.beforeValue} label={`${row.field}, Después`} /> },
];

const valueColumns: GridColDef<ChangeReviewRow>[] = [
  { ...WRAP_TEXT_COLUMN, field: 'field', headerName: 'Campo', flex: 0.7, sortable: false,
    renderCell: ({ row }) => <span className="text-sm font-normal text-primary-color">{row.field}</span> },
  { ...WRAP_TEXT_COLUMN, field: 'value', headerName: 'Valor', flex: 1.3, sortable: false,
    renderCell: ({ row }) => <ChangeValue value={row.value} valueType={row.valueType} presentation={row.afterValue} label={row.field} /> },
];

export function ChangeComparison({ context, sortByField = false, emptyMessage }: {
  context: Pick<ChangeReviewContext, 'changes' | 'changePresentation' | 'requestedEffect' | 'isRequestedScope'>;
  sortByField?: boolean;
  emptyMessage?: string;
}) {
  if (context.changePresentation === 'Removal') return null;
  const onlyValues = context.changePresentation === 'Values' || context.isRequestedScope;
  const changed = onlyValues ? [] : context.changes.filter(change => !change.isNewValue);
  const created = context.changes.filter(change => (onlyValues || change.isNewValue) && change.afterHasValue !== false);
  if (onlyValues && created.length === 0 && !emptyMessage) return null;
  const title = context.isRequestedScope ? 'Alcance solicitado' : 'Datos afectados';
  return <section aria-label={title} className="min-w-0 flex flex-col gap-2 border-t border-soft pt-3">
    <h3 className="text-sm font-medium text-primary-color">{title}</h3>
    {context.requestedEffect && <ExpandableText text={context.requestedEffect} />}
    {changed.length > 0 && <ChangeGrid changes={changed} columns={comparisonColumns} sortByField={sortByField} />}
    {created.length > 0 && <ChangeGrid changes={created} columns={valueColumns} sortByField={sortByField} />}
    {changed.length === 0 && created.length === 0 && !context.requestedEffect &&
      <p className="m-0 text-sm text-secondary-color">{emptyMessage ??
        'No hay una comparación legible disponible para esta solicitud.'}</p>}
  </section>;
}

function ChangeGrid({ changes, columns, sortByField }: {
  changes: ChangeReviewField[];
  columns: GridColDef<ChangeReviewRow>[];
  sortByField: boolean;
}) {
  // Una misma propuesta puede repetir nombres de campos en entidades distintas.
  const rows = changes.map((change, index) => ({ ...change, id: index, value: change.after }));
  const gridColumns = sortByField ? columns.map(column => column.field === 'field'
    ? { ...column, sortable: true, sortComparator: (a: string, b: string) => a.localeCompare(b, 'es-AR') }
    : column) : columns;
  const pageSize = Math.max(1, Math.min(rows.length, 100));
  const requiresInternalScroll = rows.length > 8;

  return <div className="governed-change-grid-scroll min-w-0 overflow-hidden">
    <DataGrid
      className="governed-change-grid"
      rows={rows}
      columns={gridColumns}
      autoHeight={!requiresInternalScroll}
      hideFooter
      disableRowSelectionOnClick
      columnHeaderHeight={44}
      paginationModel={{ page: 0, pageSize }}
      pageSizeOptions={[pageSize]}
      scrollMask={requiresInternalScroll}
      initialState={{
        sorting: sortByField ? { sortModel: [{ field: 'field', sort: 'asc' }] } : undefined,
      }}
      sx={{ '& .MuiDataGrid-cell': { whiteSpace: 'pre-wrap', overflowWrap: 'anywhere', alignItems: 'flex-start', paddingTop: '0.75rem', paddingBottom: '0.75rem' } }}
      style={requiresInternalScroll
        ? { height: '32rem', minHeight: 0 }
        : { minHeight: 0, maxHeight: 'none' }}
    />
  </div>;
}
