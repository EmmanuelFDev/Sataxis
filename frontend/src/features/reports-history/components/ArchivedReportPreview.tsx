import { useEffect, useId, useMemo, useState } from 'react';
import CustomSelect from '@/components/ui/selects/CustomSelect/CustomSelect';
import { DataTable } from '@/shared/ui/DataTable/DataTable';
import type { DataTableColDef } from '@/shared/ui/DataTable/DataTable.types';
import { DetailPanelLoading } from '@/shared/ui/SplitLayout/DetailPanelLoading';
import { Pagination } from '@/shared/ui/Pagination/Pagination';
import type { ReportRun } from '../domain/reportRunTypes';
import type { ReportWorkbookPreview } from '../api/reportsHistoryRepository';

type WorkbookRow = {
  id: number;
  cells: readonly string[];
};

const REPORT_HORIZONTAL_NAVIGATION_TOUR = {
  storageKey: 'sataxis:reports:horizontal-navigation-tour:v1',
} as const;

function columnLetter(index: number) {
  let value = index + 1;
  let label = '';
  while (value > 0) {
    value--;
    label = String.fromCharCode(65 + value % 26) + label;
    value = Math.floor(value / 26);
  }
  return label;
}

function useArchivedFileUrl(file: Blob | undefined, run: ReportRun | null) {
  const [url, setUrl] = useState('');
  useEffect(() => {
    setUrl('');
    if (!file || !run) return;
    const type = run.contentType === 'application/pdf'
      ? 'application/pdf'
      : run.contentType.includes('html') || run.content?.trimStart().startsWith('<')
        || run.format.toUpperCase() === 'HTML' || run.format.toUpperCase() === 'PDF'
        ? 'text/html;charset=utf-8'
        : 'text/plain;charset=utf-8';
    const objectUrl = URL.createObjectURL(new Blob([file], { type }));
    setUrl(objectUrl);
    return () => URL.revokeObjectURL(objectUrl);
  }, [file, run]);
  return url;
}

function WorkbookView({
  preview,
  loading,
  sheet,
  onSheetChange,
  onPageChange,
}: {
  preview: ReportWorkbookPreview;
  loading: boolean;
  sheet: number;
  onSheetChange: (value: number) => void;
  onPageChange: (page: number, pageSize: number) => void;
}) {
  const selectId = useId();
  const columns = useMemo<DataTableColDef<WorkbookRow>[]>(() => [
    {
      field: 'id',
      headerName: '#',
      width: 52,
      minWidth: 52,
      sortable: false,
      resizable: false,
      align: 'center',
      headerAlign: 'center',
      pinned: 'left',
      headerClassName: 'border-r border-soft',
      cellClassName: 'rounded-l-lg border-r border-soft text-secondary-color',
      renderHeader: () => <div className="w-full text-center">#</div>,
      renderCell: ({ row }: { row: WorkbookRow }) => (
        <div className="w-full text-center text-sm font-normal tabular-nums text-secondary-color">
          {row.id}
        </div>
      ),
    },
    ...Array.from({ length: preview.columnCount }, (_, index) => ({
      field: `cell${index}`,
      headerName: columnLetter(index),
      minWidth: 170,
      flex: 1,
      sortable: false,
      renderCell: ({ row }: { row: WorkbookRow }) => {
        const value = row.cells[index] ?? '';
        return <div className="w-full truncate text-sm font-normal text-primary-color" title={value}>{value}</div>;
      },
    })),
    {
      field: '__horizontal_navigation__',
      headerName: '',
      width: 28,
      minWidth: 28,
      sortable: false,
      resizable: false,
      pinned: 'right',
      headerClassName: '!px-0',
      cellClassName: '!px-0 rounded-r-lg',
      renderCell: () => null,
    },
  ], [preview.columnCount]);
  const rows = useMemo<WorkbookRow[]>(() => preview.rows.map((cells, index) => ({
    id: (preview.page - 1) * preview.pageSize + index + 1,
    cells,
  })), [preview]);
  const hasSheetSelector = preview.sheetNames.length > 1;
  const hasPagination = preview.total > preview.pageSize;
  const sheetControl = hasSheetSelector ? (
    <div className="sharedPaginationPageSize px-0 flex items-center gap-2">
      <span className="hidden lg:flex">Hoja del libro</span>
      <CustomSelect
        id={selectId}
        ariaLabel="Hoja del libro"
        name="hoja-historica"
        value={sheet}
        options={preview.sheetNames.map((name, index) => ({ value: index, label: name }))}
        onChange={event => onSheetChange(Number(event.target.value))}
        size="sm"
        className="max-h-[30px] w-32"
      />
    </div>
  ) : null;

  return <div className="flex h-full min-h-0 flex-1 flex-col gap-2">
    <div className="flex min-h-0 flex-1 overflow-hidden">
      <DataTable<WorkbookRow>
        rows={rows}
        columns={columns}
        loading={loading}
        getRowId={row => row.id}
        rowHeight={50}
        rowDividers
        emphasizedHeader
        horizontalNavigation="viewport"
        horizontalNavigationTour={REPORT_HORIZONTAL_NAVIGATION_TOUR}
        disableHorizontalScroll={false}
        animated={false}
        className="h-full min-h-0 flex-1 !rounded-none !border-0"
      />
    </div>
    {(hasSheetSelector || hasPagination) && (hasPagination ? <div className="min-w-0 shrink-0">
        <Pagination
          page={preview.page}
          pageSize={preview.pageSize}
          total={preview.total}
          loading={loading}
          itemLabel="filas"
          pageSizeOptions={[10, 25, 50, 100]}
          onPageChange={onPageChange}
          additionalControls={sheetControl}
        />
      </div> : <div className="flex min-h-[46px] shrink-0 items-center justify-end px-[5px]">
        {sheetControl}
      </div>)}
  </div>;
}

export function ArchivedReportPreview({
  run,
  file,
  workbook,
  loading,
  error,
  isWorkbook,
  sheet,
  onSheetChange,
  onPageChange,
}: {
  run: ReportRun | null;
  file?: Blob;
  workbook?: ReportWorkbookPreview;
  loading: boolean;
  error: Error | null;
  isWorkbook: boolean;
  sheet: number;
  onSheetChange: (value: number) => void;
  onPageChange: (page: number, pageSize: number) => void;
}) {
  const url = useArchivedFileUrl(file, run);
  if (error) return <p role="alert" className="p-4 text-primary-color">{error.message || 'No se pudo abrir el archivo histórico.'}</p>;
  if (!run || loading) return <DetailPanelLoading message={null} />;
  if (run.status.toLowerCase() !== 'completed') return <p role="status" className="p-4 text-secondary-color">Esta ejecución todavía no tiene un archivo histórico completado.</p>;
  if (isWorkbook) return workbook
    ? <WorkbookView preview={workbook} loading={loading} sheet={sheet} onSheetChange={onSheetChange} onPageChange={onPageChange} />
    : <p role="status" className="p-4 text-secondary-color">El libro histórico no contiene hojas.</p>;
  if (!url) return <p role="status" className="p-4 text-secondary-color">Preparando archivo histórico...</p>;
  const isPdf = run.contentType === 'application/pdf';
  return <iframe
    title={`Archivo histórico ${run.runNumber}`}
    src={url}
    sandbox={isPdf ? undefined : ''}
    className="h-full min-h-[520px] w-full rounded-lg border border-soft bg-white"
  />;
}
