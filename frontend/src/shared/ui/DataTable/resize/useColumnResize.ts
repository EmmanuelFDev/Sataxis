import type { GridColDef, GridValidRowModel } from '@mui/x-data-grid';
import { useCallback, useEffect, useRef, useState } from 'react';
import { MIN_COLUMN_WIDTH } from '../DataTable.constants';
import type { DataTableColDef } from '../DataTable.types';

export interface UseColumnResizeParams {
  containerRef: React.RefObject<HTMLDivElement | null>;
  onColumnResizeEnd?: (field: string, newWidth: number) => void;
}

export interface ColumnResizeModel<T extends GridValidRowModel = GridValidRowModel> {
  columnWidths: Record<string, number>;
  resizingField: string | null;
  handleResizeStart: (
    col: GridColDef<T> | DataTableColDef<T>,
    e: React.PointerEvent<HTMLDivElement>
  ) => void;
  handleResizeKeyDown: (
    col: GridColDef<T> | DataTableColDef<T>,
    e: React.KeyboardEvent<HTMLDivElement>
  ) => void;
  setColumnWidth: (field: string, width: number) => void;
}

interface DragState {
  pointerId: number;
  field: string;
  startX: number;
  initialWidth: number;
  minW: number;
  currentWidth: number;
  rAFId: number | null;
  targetElement: HTMLElement;
}

export function useColumnResize<T extends GridValidRowModel = GridValidRowModel>({
  containerRef,
  onColumnResizeEnd,
}: UseColumnResizeParams): ColumnResizeModel<T> {
  const [columnWidths, setColumnWidths] = useState<Record<string, number>>({});
  const [resizingField, setResizingField] = useState<string | null>(null);
  const dragStateRef = useRef<DragState | null>(null);

  const cleanupBodyStyles = useCallback(() => {
    document.body.style.removeProperty('cursor');
    document.body.style.removeProperty('user-select');
  }, []);

  const setColumnWidth = useCallback((field: string, width: number) => {
    setColumnWidths((prev) => ({
      ...prev,
      [field]: Math.max(MIN_COLUMN_WIDTH, Math.round(width)),
    }));
  }, []);

  const handleResizeStart = useCallback(
    (col: GridColDef<T> | DataTableColDef<T>, e: React.PointerEvent<HTMLDivElement>) => {
      e.preventDefault();
      e.stopPropagation();

      const target = e.currentTarget;
      const pointerId = e.pointerId;
      const field = col.field;
      const startX = e.clientX;
      const headerCell = target.parentElement;
      const initialWidth = headerCell
        ? headerCell.getBoundingClientRect().width
        : typeof col.width === 'number'
          ? col.width
          : 100;
      const minW = typeof col.minWidth === 'number' ? col.minWidth : MIN_COLUMN_WIDTH;

      try {
        target.setPointerCapture(pointerId);
      } catch {
        // Ignorar si el navegador no permite capturar en este contexto
      }

      setResizingField(field);
      document.body.style.setProperty('cursor', 'col-resize');
      document.body.style.setProperty('user-select', 'none');

      const dragState: DragState = {
        pointerId,
        field,
        startX,
        initialWidth,
        minW,
        currentWidth: initialWidth,
        rAFId: null,
        targetElement: target,
      };
      dragStateRef.current = dragState;

      const onPointerMove = (moveEvent: PointerEvent) => {
        if (!dragStateRef.current || dragStateRef.current.pointerId !== moveEvent.pointerId) {
          return;
        }

        const deltaX = moveEvent.clientX - dragState.startX;
        const newWidth = Math.max(dragState.minW, Math.round(dragState.initialWidth + deltaX));
        dragState.currentWidth = newWidth;

        // Actualización inmediata de la variable CSS en el contenedor para visualización en tiempo real
        if (containerRef.current) {
          const safeField = dragState.field.replace(/[^a-zA-Z0-9_-]/g, '_');
          containerRef.current.style.setProperty(
            `--col-width-${safeField}`,
            `${newWidth}px`
          );
        }
      };

      const finishDrag = (endEvent: PointerEvent) => {
        if (!dragStateRef.current || dragStateRef.current.pointerId !== endEvent.pointerId) {
          return;
        }

        const finalWidth = dragState.currentWidth;
        const fieldName = dragState.field;
        const safeField = fieldName.replace(/[^a-zA-Z0-9_-]/g, '_');

        try {
          target.releasePointerCapture(pointerId);
        } catch {
          // Ignorar si ya fue liberado
        }

        window.removeEventListener('pointermove', onPointerMove);
        window.removeEventListener('pointerup', finishDrag);
        window.removeEventListener('pointercancel', finishDrag);

        // Limpiar la variable CSS temporal para que tome el relevo el estado definitivo de React
        if (containerRef.current) {
          containerRef.current.style.removeProperty(`--col-width-${safeField}`);
        }

        cleanupBodyStyles();

        // Commit final en React al liberar el puntero
        setColumnWidths((prev) => ({
          ...prev,
          [fieldName]: finalWidth,
        }));
        setResizingField(null);
        dragStateRef.current = null;

        onColumnResizeEnd?.(fieldName, finalWidth);
      };

      window.addEventListener('pointermove', onPointerMove);
      window.addEventListener('pointerup', finishDrag);
      window.addEventListener('pointercancel', finishDrag);
    },
    [containerRef, cleanupBodyStyles, onColumnResizeEnd]
  );

  // Soporte de accesibilidad por teclado
  const handleResizeKeyDown = useCallback(
    (col: GridColDef<T> | DataTableColDef<T>, e: React.KeyboardEvent<HTMLDivElement>) => {
      const field = col.field;
      const step = e.shiftKey ? 20 : 5;
      const currentWidth =
        columnWidths[field] ??
        (typeof col.width === 'number' ? col.width : 100);
      const minW = typeof col.minWidth === 'number' ? col.minWidth : MIN_COLUMN_WIDTH;

      if (e.key === 'ArrowLeft') {
        e.preventDefault();
        const next = Math.max(minW, currentWidth - step);
        setColumnWidths((prev) => ({ ...prev, [field]: next }));
        onColumnResizeEnd?.(field, next);
      } else if (e.key === 'ArrowRight') {
        e.preventDefault();
        const next = currentWidth + step;
        setColumnWidths((prev) => ({ ...prev, [field]: next }));
        onColumnResizeEnd?.(field, next);
      }
    },
    [columnWidths, onColumnResizeEnd]
  );

  // Limpieza defensiva al desmontar
  useEffect(() => {
    return () => {
      cleanupBodyStyles();
      if (dragStateRef.current?.rAFId !== null && dragStateRef.current?.rAFId !== undefined) {
        cancelAnimationFrame(dragStateRef.current.rAFId);
      }
    };
  }, [cleanupBodyStyles]);

  return {
    columnWidths,
    resizingField,
    handleResizeStart,
    handleResizeKeyDown,
    setColumnWidth,
  };
}
