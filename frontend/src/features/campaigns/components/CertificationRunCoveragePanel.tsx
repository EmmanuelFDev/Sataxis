import { useEffect, useMemo, useState } from 'react';
import type { GridColDef, GridSortModel } from '@mui/x-data-grid';
import { Button } from '@/components/ui/button';
import { CellTextStack } from '@/shared/ui/CellTextStack/CellTextStack';
import { DataGrid } from '@/shared/ui/DataGrid/DataGrid';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { Pagination } from '@/shared/ui/Pagination/Pagination';
import type { CertificationRunCoverageRow } from '../domain/certificationRunCoverage.types';
import { certificationPercentage } from '../domain/certificationRunOverview.types';
import { CertificationTableMessage } from './CertificationTableMessage';
import { CertificationSummarySectionHeader } from './CertificationSummarySectionHeader';
import { normalizeSearchText } from '@/shared/utils/textSearch';

const primaryClassName = 'text-sm font-medium text-primary-color whitespace-normal break-words';
const secondaryClassName = 'text-xs font-normal text-secondary-color whitespace-normal break-words';
const coverageHeaderHeight = 56;
const coverageRowHeight = 45;

function CoverageFindingValue({ value, title }: { value: number; title: string }) {
  return <span
    className={`text-sm ${value > 0 ? 'font-medium text-primary-color' : 'font-normal text-secondary-color'}`}
    title={title}
  >
    {value > 0 ? `${value.toLocaleString('es-AR')} ${value === 1 ? 'desvío' : 'desvíos'}` : 'Sin desvíos'}
  </span>;
}

const columns: GridColDef<CertificationRunCoverageRow>[] = [
  {
    field: 'label', headerName: 'Alcance', minWidth: 120, flex: 1.05,
    renderCell: ({ row }) => <CellTextStack primary={row.label} primaryClassName={primaryClassName} />
  },
  {
    field: 'completelyEvaluatedPeople', headerName: 'Identidades con evaluación completa', minWidth: 150, flex: 1.2,
    description: 'Identidades con evaluación completa, incluidas quienes no necesitan accesos en este alcance.',
    renderCell: ({ row }) => <CellTextStack primary={`${row.completelyEvaluatedPeople.toLocaleString('es-AR')} de ${row.people.toLocaleString('es-AR')} · ${certificationPercentage(row.completelyEvaluatedPeople, row.people)}`}
      secondary={`${row.coverageIncompletePeople.toLocaleString('es-AR')} con cobertura incompleta`}
      primaryClassName={primaryClassName} secondaryClassName={secondaryClassName} />
  },
  {
    field: 'evaluatedAccesses', headerName: 'Accesos evaluados', minWidth: 145, flex: 1.1,
    description: 'Accesos evaluados sobre Roles y Permisos Técnicos aplicables registrados. Las capturas incompletas pueden omitir accesos desconocidos.',
    renderCell: ({ row }) => <CellTextStack
      primary={row.applicableAccesses > 0 ? `${row.evaluatedAccesses.toLocaleString('es-AR')} de ${row.applicableAccesses.toLocaleString('es-AR')} · ${certificationPercentage(row.evaluatedAccesses, row.applicableAccesses)}`
        : row.hasIncompleteEvidence ? 'Sin accesos registrados' : 'Sin accesos aplicables'}
      secondary={row.applicableAccesses > 0 ? `${row.notEvaluableAccesses.toLocaleString('es-AR')} no evaluables`
        : row.hasIncompleteEvidence ? 'Cobertura no calculable; falta evidencia' : 'Cobertura no calculable'}
      primaryClassName={primaryClassName} secondaryClassName={secondaryClassName} />
  },
  {
    field: 'accessFindings', headerName: 'Desvíos de accesos', minWidth: 110, flex: 0.75,
    description: 'Desvíos de Roles y Permisos Técnicos dentro del grupo.',
    renderCell: ({ row }) => <CoverageFindingValue value={row.accessFindings}
      title="Roles y Permisos Técnicos con desvíos en este grupo. Incluye desvíos conocidos aunque la Identidad tenga cobertura incompleta." />
  },
  {
    field: 'accountFindings', headerName: 'Desvíos de cuentas', minWidth: 110, flex: 0.75,
    description: 'Desvíos de Cuentas dentro del grupo, separados de los Roles y Permisos Técnicos.',
    renderCell: ({ row }) => <CoverageFindingValue value={row.accountFindings}
      title="Desvíos de Cuentas en este grupo. Se conservan separados de los Roles y Permisos Técnicos con desvíos." />
  },
];

export type CertificationRunCoverageDisplayMode = 'show-more' | 'pagination';

export interface CertificationRunCoveragePanelProps {
  title: string;
  subtitle: string;
  rows: CertificationRunCoverageRow[];
  displayMode?: CertificationRunCoverageDisplayMode;
  pageSize?: number;
  itemLabel: { singular: string; plural: string };
  remote?: {
    total: number;
    unfilteredTotal: number;
    page: number;
    pageSize: number;
    search: string;
    sortModel: GridSortModel;
    loading: boolean;
    refreshing: boolean;
    error: string | null;
    onSearchChange: (search: string) => void;
    onSortModelChange: (sort: GridSortModel) => void;
    onPageChange: (page: number, pageSize: number) => void;
    onRetry: () => void;
  };
  hideHeader?: boolean;
}

function percentageValue(value: number, total: number): number {
  return total > 0 ? value / total : -1;
}

function coverageSortValue(row: CertificationRunCoverageRow, field: string): string | number {
  switch (field) {
    case 'label': return normalizeSearchText(row.label);
    case 'completelyEvaluatedPeople': return percentageValue(row.completelyEvaluatedPeople, row.people);
    case 'evaluatedAccesses': return percentageValue(row.evaluatedAccesses, row.applicableAccesses);
    case 'accessFindings': return row.accessFindings;
    case 'accountFindings': return row.accountFindings;
    default: return normalizeSearchText(row.label);
  }
}

function compareCoverageRows(left: CertificationRunCoverageRow, right: CertificationRunCoverageRow, sortModel: GridSortModel): number {
  const selectedSort = sortModel[0];
  if (!selectedSort?.sort) {
    return (right.accessFindings + right.accountFindings) - (left.accessFindings + left.accountFindings)
      || right.people - left.people
      || left.label.localeCompare(right.label, 'es-AR', { sensitivity: 'base', numeric: true });
  }

  const leftValue = coverageSortValue(left, selectedSort.field);
  const rightValue = coverageSortValue(right, selectedSort.field);
  const comparison = typeof leftValue === 'number' && typeof rightValue === 'number'
    ? leftValue - rightValue
    : String(leftValue).localeCompare(String(rightValue), 'es-AR', { sensitivity: 'base', numeric: true });
  const direction = selectedSort.sort === 'asc' ? 1 : -1;
  return comparison * direction
    || left.label.localeCompare(right.label, 'es-AR', { sensitivity: 'base', numeric: true });
}

export function CertificationRunCoveragePanel({
  title,
  subtitle,
  rows,
  displayMode = 'show-more',
  pageSize = 5,
  itemLabel,
  remote,
  hideHeader = false,
}: CertificationRunCoveragePanelProps) {
  const [expanded, setExpanded] = useState(false);
  const [search, setSearch] = useState('');
  const [sortModel, setSortModel] = useState<GridSortModel>([
    { field: 'label', sort: 'asc' },
  ]);
  const [page, setPage] = useState(1);
  const safePageSize = Math.max(1, pageSize);
  const [localPageSize, setLocalPageSize] = useState(safePageSize);
  const identity = rows.map(row => row.id).join('\u0000');
  useEffect(() => {
    if (remote) return;
    setExpanded(false);
    setPage(1);
    setLocalPageSize(safePageSize);
  }, [title, identity, displayMode, safePageSize, remote]);

  const normalizedSearch = normalizeSearchText(remote?.search ?? search);
  const filtered = useMemo(() => remote ? rows : rows.filter(row =>
    !normalizedSearch || normalizeSearchText(row.label).includes(normalizedSearch)), [normalizedSearch, rows, remote]);
  const ordered = useMemo(() => remote ? filtered : [...filtered].sort((left, right) =>
    compareCoverageRows(left, right, sortModel)), [filtered, sortModel, remote]);
  const total = remote?.total ?? ordered.length;
  const unfilteredTotal = remote?.unfilteredTotal ?? rows.length;
  const effectivePageSize = remote?.pageSize ?? localPageSize;
  const pageCount = Math.max(1, Math.ceil(total / effectivePageSize));
  const currentPage = remote?.page ?? Math.min(page, pageCount);
  const effectiveExpanded = remote ? remote.pageSize > safePageSize : expanded;
  const paginationVisible = (displayMode === 'pagination' || remote && effectiveExpanded)
    && total > effectivePageSize;
  const visible = remote ? rows : displayMode === 'pagination'
    ? ordered.slice((currentPage - 1) * effectivePageSize, currentPage * effectivePageSize)
    : expanded ? ordered : ordered.slice(0, safePageSize);

  const handleSearchChange = (value: string) => {
    if (remote) { remote.onSearchChange(value); return; }
    setSearch(value);
    setExpanded(false);
    setPage(1);
  };

  const handleSortModelChange = (model: GridSortModel) => {
    if (remote) { remote.onSortModelChange(model.slice(0, 1)); return; }
    setSortModel(model.slice(0, 1));
    setExpanded(false);
    setPage(1);
  };

  const headerControls = unfilteredTotal > 0 || remote ? <>
    <SearchInput
      value={remote?.search ?? search}
      debounceMs={0}
      onSearchChange={handleSearchChange}
      placeholder="Buscar cobertura por nombre..."
    />
    {normalizedSearch && !remote?.loading && <span className="shrink-0 text-xs text-secondary-color">
      {total.toLocaleString('es-AR')} de {unfilteredTotal.toLocaleString('es-AR')}
    </span>}
  </> : undefined;
  const rowCount = unfilteredTotal > 0
    ? `${unfilteredTotal.toLocaleString('es-AR')} ${unfilteredTotal === 1 ? itemLabel.singular : itemLabel.plural}`
    : `Sin ${itemLabel.plural}`;

  return <section aria-label={title}>
    {!hideHeader && <CertificationSummarySectionHeader
      title={title}
      subtitle={subtitle}
      action={rowCount}
      controls={headerControls}
    />}
    {hideHeader && <div className="mb-3 flex min-w-0 items-center justify-between gap-3">
      <div className="flex min-w-0 items-center gap-2">
        {headerControls}
      </div>
      <span className="shrink-0 text-xs font-normal text-secondary-color">{rowCount}</span>
    </div>}
    {remote?.loading ? <CertificationTableMessage>Consultando cobertura...</CertificationTableMessage>
      : remote?.error ? <CertificationTableMessage>{remote.error}
        <Button variant="ghost" size="sm" onClick={remote.onRetry}>Reintentar</Button>
      </CertificationTableMessage> : unfilteredTotal > 0 ? <>
      {total > 0 ? <>
        <div
          className={paginationVisible ? 'min-w-0' : undefined}
          style={paginationVisible ? {
            minHeight: `${coverageHeaderHeight + effectivePageSize * coverageRowHeight}px`,
          } : undefined}
          aria-busy={remote?.refreshing || undefined}
        >
          <DataGrid
            className="certificationSummaryCoverage"
            emphasizedHeader
            autoHeight
            rows={visible}
            columns={columns}
            getRowId={row => row.id}
            rowHeight={coverageRowHeight}
            getRowHeight={() => 'auto'}
            getEstimatedRowHeight={() => coverageRowHeight}
            sx={{
              '& .MuiDataGrid-cell': {
                minHeight: `${coverageRowHeight}px !important`,
                py: 2,
                whiteSpace: 'normal',
                overflowWrap: 'anywhere',
                display: 'flex',
                alignItems: 'center',
              },
              '& .MuiDataGrid-columnHeaderTitle': { whiteSpace: 'normal', lineHeight: 1.3 },
            }}
            sortingMode="server"
            sortModel={remote?.sortModel ?? sortModel}
            onSortModelChange={handleSortModelChange}
            disableRowSelectionOnClick
            disableColumnMenu
            hideFooter
          />
        </div>
        {displayMode === 'show-more' && total > safePageSize && <div className="flex justify-center pt-3">
          <Button variant="ghost" size="sm" onClick={() => remote
            ? remote.onPageChange(1, effectiveExpanded ? safePageSize : Math.min(total, 100))
            : setExpanded(value => !value)}>
            {effectiveExpanded ? 'Mostrar menos' : `Mostrar ${((remote ? Math.min(total, 100) : total) - visible.length).toLocaleString('es-AR')} más`}
          </Button>
        </div>}
        {paginationVisible && <div className="mt-2 border-t border-soft pt-1">
          <Pagination
            page={currentPage}
            pageSize={effectivePageSize}
            total={total}
            itemLabel="coberturas"
            pageSizeOptions={[5, 10, 20]}
            loading={remote?.refreshing}
            onPageChange={(nextPage, nextPageSize) => {
              if (remote) {
                remote.onPageChange(nextPage, nextPageSize);
                return;
              }
              setLocalPageSize(nextPageSize);
              setPage(nextPageSize === effectivePageSize ? nextPage : 1);
            }}
          />
        </div>}
      </> : <CertificationTableMessage>No hay coberturas que coincidan con la búsqueda.</CertificationTableMessage>}
    </> : <CertificationTableMessage>Sin datos de cobertura disponibles para esta ejecución.</CertificationTableMessage>}
  </section>;
}
