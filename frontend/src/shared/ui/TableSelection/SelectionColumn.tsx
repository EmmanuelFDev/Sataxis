import { Checkbox } from '@/components/ui/checkbox';
import { UiTooltip } from '@/components/tooltip/tooltip';
import type { GridValidRowModel } from '@mui/x-data-grid';
import { useCallback, useMemo } from 'react';
import {
  useTableSelectionSelector,
  useTableSelectionStore,
} from './TableSelectionContext';
import { cn } from '@/lib/utils';
import type { DataTableColDef } from '../DataTable/DataTable.types';
const selectEnabled = (selection: { enabled: boolean }) => selection.enabled;
const selectAllSelected = (selection: { isAllSelected: boolean }) => selection.isAllSelected;
const selectSomeSelected = (selection: { isSomeSelected: boolean }) => selection.isSomeSelected;
const selectHasSelectableRows = (selection: { hasSelectableRows: boolean }) => selection.hasSelectableRows;

interface SelectionCheckboxCellProps {
  checked: boolean;
  indeterminate?: boolean;
  disabled?: boolean;
  disabledReason?: string;
  onCheckedChange: (checked: boolean, isShift?: boolean) => void;
  'aria-label': string;
  isHeader?: boolean;
}

function SelectionCheckboxCell({
  checked,
  indeterminate,
  disabled = false,
  disabledReason,
  onCheckedChange,
  'aria-label': ariaLabel,
  isHeader = false,
}: SelectionCheckboxCellProps) {
  const checkboxNode = (
    <div
      className={cn(
        "group/check selection-checkbox-container box-border flex h-full w-full select-none items-center justify-center leading-none relative z-50",
        disabled ? "cursor-not-allowed" : "cursor-pointer"
      )}
      onMouseDown={(e) => e.stopPropagation()}
      onClick={(e) => {
        e.stopPropagation();
        if (!disabled) onCheckedChange(!checked, e.shiftKey);
      }}
    >
      <Checkbox
        checked={checked}
        indeterminate={indeterminate}
        disabled={disabled}
        tabIndex={-1}
        aria-label={ariaLabel}
        className={cn(
          'size-4 rounded-[4px] after:inset-0 transition-opacity duration-150 shadow-none leading-none flex items-center justify-center [&_svg]:!stroke-white [&_svg]:!text-white [&_svg]:stroke-[2.5] [&_svg]:block',
          (checked || indeterminate)
            ? '!bg-[#5e6ad2] !border-[#5e6ad2] !text-white border-[#5e6ad2] opacity-100'
            : disabled
              ? '!border border-slate-200 dark:border-slate-800 bg-slate-100/60 opacity-40'
              : isHeader
                ? '!border border-slate-300 dark:border-slate-600 bg-white dark:bg-slate-900 group-hover/check:!border-[#5e6ad2] opacity-100'
                : '!border border-slate-300 dark:border-slate-600 bg-white dark:bg-slate-900 group-hover/check:!border-[#5e6ad2] opacity-0 group-hover:opacity-100 group-focus-within:opacity-100'
        )}
      />
    </div>
  );

  if (disabled && disabledReason) {
    return (
      <UiTooltip text={disabledReason} side="top" align="center" triggerClassName="w-full h-full flex items-center justify-center">
        {checkboxNode}
      </UiTooltip>
    );
  }

  return checkboxNode;
}

export function TableSelectionHeaderCheckbox() {
  const store = useTableSelectionStore();
  const enabled = useTableSelectionSelector(selectEnabled);
  const isAllSelected = useTableSelectionSelector(selectAllSelected);
  const isSomeSelected = useTableSelectionSelector(selectSomeSelected);
  const hasSelectableRows = useTableSelectionSelector(selectHasSelectableRows);
  const handleCheckedChange = useCallback(() => {
    const selection = store.getSnapshot();
    if (!selection.hasSelectableRows) return;
    if (selection.isAllSelected) {
      selection.deselectCurrentPage();
    } else {
      selection.selectAll();
    }
  }, [store]);

  if (!enabled) return null;

  const tooltipText = !hasSelectableRows
    ? 'No hay elementos elegibles en esta página'
    : isAllSelected
      ? 'Deseleccionar página actual'
      : 'Seleccionar página actual';

  return (
    <UiTooltip
      text={tooltipText}
      side="bottom"
      align="center"
      triggerClassName="w-full h-full flex items-center justify-center"
    >
      <SelectionCheckboxCell
        checked={isAllSelected}
        indeterminate={!isAllSelected && isSomeSelected}
        disabled={!hasSelectableRows}
        isHeader={true}
        onCheckedChange={handleCheckedChange}
        aria-label="Seleccionar página actual"
      />
    </UiTooltip>
  );
}

export function TableSelectionGroupCheckbox<T>({
  rows,
  getRowId,
  label,
}: {
  rows: readonly T[];
  getRowId: (row: T) => string | number;
  label: string;
}) {
  const store = useTableSelectionStore<T>();
  const enabled = useTableSelectionSelector<T, boolean>(useCallback(selection => selection.enabled, []));
  const selectedSet = useTableSelectionSelector<T, Set<string | number>>(
    useCallback(selection => selection.selectedSet, []),
  );
  const isRowSelectable = useTableSelectionSelector<T, ((row: T) => boolean) | undefined>(
    useCallback(selection => selection.isRowSelectable, []),
  );
  const selectableIds = useMemo(
    () => rows.filter(row => isRowSelectable?.(row) ?? true).map(getRowId),
    [getRowId, isRowSelectable, rows],
  );
  const selectedCount = selectableIds.filter(id => selectedSet.has(id)).length;
  const hasSelectableRows = selectableIds.length > 0;
  const isAllSelected = hasSelectableRows && selectedCount === selectableIds.length;
  const isSomeSelected = selectedCount > 0 && !isAllSelected;

  const handleCheckedChange = useCallback(() => {
    const selection = store.getSnapshot();
    const currentSelectableIds = rows
      .filter(row => selection.isRowSelectable?.(row) ?? true)
      .map(getRowId);
    if (currentSelectableIds.length === 0) return;
    const allSelected = currentSelectableIds.every(id => selection.selectedSet.has(id));
    const groupIds = new Set(currentSelectableIds);
    selection.setSelectedIds(allSelected
      ? selection.selectedIds.filter(id => !groupIds.has(id))
      : Array.from(new Set([...selection.selectedIds, ...currentSelectableIds])));
  }, [getRowId, rows, store]);

  if (!enabled) return null;

  return (
    <UiTooltip
      text={!hasSelectableRows
        ? `No hay elementos elegibles en ${label}`
        : isAllSelected
          ? `Deseleccionar ${label}`
          : `Seleccionar ${label}`}
      side="bottom"
      align="center"
      triggerClassName="w-full h-full flex items-center justify-center"
    >
      <SelectionCheckboxCell
        checked={isAllSelected}
        indeterminate={isSomeSelected}
        disabled={!hasSelectableRows}
        isHeader
        onCheckedChange={handleCheckedChange}
        aria-label={`Seleccionar grupo ${label}`}
      />
    </UiTooltip>
  );
}

export function TableSelectionCellCheckbox<T = any>({
  rowId,
  row,
  isRowSelectable: isRowSelectableProp,
  getRowSelectableReason: getRowSelectableReasonProp,
}: {
  rowId: string | number;
  row?: T;
  isRowSelectable?: (row: T) => boolean;
  getRowSelectableReason?: (row: T) => string | undefined;
}) {
  const store = useTableSelectionStore<T>();
  const enabled = useTableSelectionSelector<T, boolean>(selectEnabled);
  const checked = useTableSelectionSelector<T, boolean>(
    useCallback((selection) => selection.selectedSet.has(rowId), [rowId]),
  );

  if (!enabled) return null;

  const selection = store.getSnapshot();
  const ctxIsRowSelectable = selection.isRowSelectable;
  const ctxGetRowSelectableReason = selection.getRowSelectableReason;
  const effectiveIsRowSelectable = isRowSelectableProp ?? ctxIsRowSelectable;
  const effectiveGetReason = getRowSelectableReasonProp ?? ctxGetRowSelectableReason;

  const selectable = row && effectiveIsRowSelectable ? effectiveIsRowSelectable(row) : true;
  const disabledReason = row && effectiveGetReason ? effectiveGetReason(row) : undefined;

  return (
    <SelectionCheckboxCell
      checked={checked}
      disabled={!selectable}
      disabledReason={disabledReason}
      onCheckedChange={(_, isShift) => (
        store.getSnapshot().toggleSelect(rowId, { isShift, mode: 'accumulate' })
      )}
      aria-label="Seleccionar fila"
    />
  );
}

/**
 * Crea la definición de columna de selección múltiple compatible con GridColDef (DataGrid y RecursiveFlexTable)
 */
export function createSelectionColumn<T extends GridValidRowModel = GridValidRowModel>(
  getRowId: (row: T) => string | number = (r: any) => r?.id,
  isRowSelectable?: (row: T) => boolean,
  getRowSelectableReason?: (row: T) => string | undefined,
): DataTableColDef<T> {
  return {
    field: '__selection__',
    headerName: '',
    width: 38,
    minWidth: 38,
    maxWidth: 38,
    sortable: false,
    flex: 0,
    filterable: false,
    disableColumnMenu: true,
    disableReorder: true,
    resizable: false,
    align: 'center',
    headerAlign: 'center',
    renderHeader: () => <TableSelectionHeaderCheckbox />,
    renderGroupHeader: ({ groupRow }) => (
      <TableSelectionGroupCheckbox
        rows={groupRow.rows}
        getRowId={getRowId}
        label={typeof groupRow.title === 'string' ? groupRow.title : groupRow.groupType}
      />
    ),
    renderCell: (params) => (
      <TableSelectionCellCheckbox
        rowId={getRowId(params.row)}
        row={params.row}
        isRowSelectable={isRowSelectable}
        getRowSelectableReason={getRowSelectableReason}
      />
    ),
  };
}
