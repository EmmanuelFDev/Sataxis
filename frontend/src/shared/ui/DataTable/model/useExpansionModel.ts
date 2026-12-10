import { useCallback, useEffect, useMemo, useState } from 'react';

export interface UseExpansionModelParams<T> {
  rows: readonly T[];
  getRowId: (row: T) => string | number;
  getChildren?: (row: T) => readonly T[] | undefined;
  defaultExpanded?: boolean;
  expandedRows?: Record<string, boolean>;
  onExpandedRowsChange?: (
    expanded: Record<string, boolean> | ((prev: Record<string, boolean>) => Record<string, boolean>)
  ) => void;
  expandedRowIds?: ReadonlySet<string | number>;
  onExpandedRowIdsChange?: (ids: ReadonlySet<string | number>) => void;
}

export interface ExpansionModel {
  isExpanded: (hierarchicalKey: string, rowId: string | number) => boolean;
  toggleRow: (hierarchicalKey: string, rowId: string | number) => void;
  expandAll: () => void;
  collapseAll: () => void;
  toggleExpandAll: () => void;
  isExpandAllActive: boolean;
}

interface NodeIdentifier {
  key: string;
  rowId: string | number;
}

export function useExpansionModel<T>({
  rows,
  getRowId,
  getChildren,
  defaultExpanded = false,
  expandedRows: propsExpandedRows,
  onExpandedRowsChange,
  expandedRowIds: propsExpandedRowIds,
  onExpandedRowIdsChange,
}: UseExpansionModelParams<T>): ExpansionModel {
  const isControlledByIds = propsExpandedRowIds !== undefined;
  const isControlledByRecord = propsExpandedRows !== undefined;
  const isControlled = isControlledByIds || isControlledByRecord;

  // Estado interno para modo no controlado
  const [internalExpanded, setInternalExpanded] = useState<Set<string | number>>(() => new Set());
  const [isExpandAllActive, setIsExpandAllActive] = useState(defaultExpanded);

  // Recolectar todos los nodos con hijos para expandAll
  const collectParentNodes = useCallback(
    (nodes: readonly T[]): NodeIdentifier[] => {
      const result: NodeIdentifier[] = [];
      const recurse = (currentNodes: readonly T[], parentKey?: string) => {
        for (let i = 0; i < currentNodes.length; i++) {
          const node = currentNodes[i];
          const rowId = getRowId(node);
          const key = parentKey ? `${parentKey}/c_${i}_${String(rowId)}` : `r_${i}_${String(rowId)}`;
          const children = getChildren ? getChildren(node) : undefined;
          if (Array.isArray(children) && children.length > 0) {
            result.push({ key, rowId });
            recurse(children, key);
          }
        }
      };
      recurse(nodes);
      return result;
    },
    [getRowId, getChildren]
  );

  const isExpanded = useCallback(
    (hierarchicalKey: string, rowId: string | number): boolean => {
      if (isControlledByIds) {
        if (!propsExpandedRowIds) return false;
        // Comprobar tanto por rowId exacto (ej. número 42), como por string, como por key jerárquica
        return (
          propsExpandedRowIds.has(rowId) ||
          propsExpandedRowIds.has(String(rowId)) ||
          propsExpandedRowIds.has(hierarchicalKey)
        );
      }

      if (isControlledByRecord) {
        if (!propsExpandedRows) return false;
        return Boolean(propsExpandedRows[hierarchicalKey] ?? propsExpandedRows[String(rowId)]);
      }

      return internalExpanded.has(hierarchicalKey);
    },
    [isControlledByIds, isControlledByRecord, propsExpandedRowIds, propsExpandedRows, internalExpanded]
  );

  const toggleRow = useCallback(
    (hierarchicalKey: string, rowId: string | number) => {
      const currentlyExpanded = isExpanded(hierarchicalKey, rowId);

      if (isControlledByIds) {
        const next = new Set<string | number>(propsExpandedRowIds);
        if (currentlyExpanded) {
          next.delete(rowId);
          next.delete(String(rowId));
          next.delete(hierarchicalKey);
          setIsExpandAllActive(false);
        } else {
          // Si el consumidor controla por IDs, agregamos el rowId y la key
          next.add(rowId);
          next.add(hierarchicalKey);
        }
        onExpandedRowIdsChange?.(next);
        return;
      }

      if (isControlledByRecord) {
        const nextRecord = { ...propsExpandedRows };
        if (currentlyExpanded) {
          delete nextRecord[hierarchicalKey];
          delete nextRecord[String(rowId)];
          setIsExpandAllActive(false);
        } else {
          nextRecord[hierarchicalKey] = true;
        }
        onExpandedRowsChange?.(nextRecord);
        return;
      }

      // En modo no controlado operamos exclusivamente con la clave jerárquica
      // para garantizar que dos ramas distintas con el mismo rowId no colisionen
      setInternalExpanded((prev) => {
        const next = new Set(prev);
        if (currentlyExpanded) {
          next.delete(hierarchicalKey);
          setIsExpandAllActive(false);
        } else {
          next.add(hierarchicalKey);
        }
        return next;
      });
    },
    [
      isExpanded,
      isControlledByIds,
      isControlledByRecord,
      propsExpandedRowIds,
      propsExpandedRows,
      onExpandedRowIdsChange,
      onExpandedRowsChange,
    ]
  );

  const expandAll = useCallback(() => {
    if (!getChildren) return;
    const parents = collectParentNodes(rows);

    if (isControlledByIds) {
      const next = new Set<string | number>();
      for (const p of parents) {
        next.add(p.rowId);
        next.add(p.key);
      }
      onExpandedRowIdsChange?.(next);
    } else if (isControlledByRecord) {
      const next: Record<string, boolean> = {};
      for (const p of parents) {
        next[p.key] = true;
        next[String(p.rowId)] = true;
      }
      onExpandedRowsChange?.(next);
    } else {
      const next = new Set<string | number>();
      for (const p of parents) {
        next.add(p.key);
        next.add(p.rowId);
      }
      setInternalExpanded(next);
    }
    setIsExpandAllActive(true);
  }, [getChildren, collectParentNodes, rows, isControlledByIds, isControlledByRecord, onExpandedRowIdsChange, onExpandedRowsChange]);

  const collapseAll = useCallback(() => {
    if (isControlledByIds) {
      onExpandedRowIdsChange?.(new Set());
    } else if (isControlledByRecord) {
      onExpandedRowsChange?.({});
    } else {
      setInternalExpanded(new Set());
    }
    setIsExpandAllActive(false);
  }, [isControlledByIds, isControlledByRecord, onExpandedRowIdsChange, onExpandedRowsChange]);

  const toggleExpandAll = useCallback(() => {
    if (isExpandAllActive) {
      collapseAll();
    } else {
      expandAll();
    }
  }, [isExpandAllActive, expandAll, collapseAll]);

  // Manejo de defaultExpanded al montar
  useEffect(() => {
    if (defaultExpanded && getChildren && !isControlled) {
      expandAll();
    }
  }, [defaultExpanded, getChildren, isControlled, expandAll]);

  return useMemo(
    () => ({
      isExpanded,
      toggleRow,
      expandAll,
      collapseAll,
      toggleExpandAll,
      isExpandAllActive,
    }),
    [isExpanded, toggleRow, expandAll, collapseAll, toggleExpandAll, isExpandAllActive]
  );
}
