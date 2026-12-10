import { useCallback, useMemo, useState, type Dispatch, type SetStateAction } from 'react';
import { useKeyboardShortcuts, type UseKeyboardShortcutsOptions } from './useKeyboardShortcuts';

/**
 * Aplana una estructura jerárquica de forma completa (incondicional).
 */
export function flattenHierarchyNodes<T>(
  items: T[],
  childKey?: string,
  getChildren?: (item: T) => readonly T[] | undefined
): T[] {
  if ((!childKey && !getChildren) || !items || items.length === 0) return items || [];
  const result: T[] = [];
  function traverse(nodes: readonly T[]) {
    for (const node of nodes) {
      result.push(node);
      const children = getChildren ? getChildren(node) : (node as any)[childKey!];
      if (Array.isArray(children) && children.length > 0) {
        traverse(children);
      }
    }
  }
  traverse(items);
  return result;
}

/**
 * Aplana únicamente los nodos que están visualmente expandidos en el árbol.
 */
export function flattenVisibleHierarchyNodes<T>(
  items: T[],
  childKey: string | undefined,
  expandedKeys: Record<string, boolean> | ReadonlySet<string | number>,
  getItemId: (item: T) => string | number,
  getChildren?: (item: T) => readonly T[] | undefined
): T[] {
  if ((!childKey && !getChildren) || !items || items.length === 0) return items || [];
  const result: T[] = [];
  const isSet = expandedKeys instanceof Set;

  function traverse(nodes: readonly T[], path: (string | number)[]) {
    for (let i = 0; i < nodes.length; i++) {
      const node = nodes[i];
      result.push(node);

      const id = getItemId(node);
      const currentPath = [...path, i];
      const uniqueKey = getChildren ? String(id) : `${id}_${currentPath.join('-')}`;

      const children = getChildren ? getChildren(node) : (node as any)[childKey!];
      const hasChildren = Array.isArray(children) && children.length > 0;
      const isExpanded = isSet
        ? ((expandedKeys as ReadonlySet<string | number>).has(uniqueKey) || (expandedKeys as ReadonlySet<string | number>).has(id))
        : Boolean((expandedKeys as Record<string, boolean>)[uniqueKey]);

      if (hasChildren && isExpanded) {
        traverse(children, currentPath);
      }
    }
  }
  traverse(items, []);
  return result;
}

const EMPTY_BATCH_IDS: (string | number)[] = [];
const EMPTY_BATCH_SET = new Set<string | number>();

export interface UseItemTreeSelectionOptions<T> {
  /** Colección de elementos raíz (planos o jerárquicos) */
  items: T[];
  /** Función pura para obtener el identificador único de un elemento */
  getItemId: (item: T) => string | number;
  /** Propiedad para acceder a los hijos en estructuras jerárquicas (opcional) */
  childKey?: string;
  /** Función pura para obtener los hijos de un nodo de forma tipada */
  getChildren?: (item: T) => readonly T[] | undefined;
  /** Elemento actualmente seleccionado (controlado) */
  selectedItem?: T | null;
  /** Callback al cambiar el elemento seleccionado */
  onSelectedItemChange?: (item: T | null) => void;
  /** Si debe aplanar toda la jerarquía en profundidad o sólo los visibles */
  traverseAllHierarchy?: boolean;
  /** Habilita la gestión de selección múltiple por lote (por defecto false) */
  enableMultiSelection?: boolean;
  /** IDs actualmente seleccionados en el lote (controlado) */
  selectedBatchIds?: (string | number)[];
  /** IDs iniciales seleccionados en el lote (no controlado) */
  defaultSelectedBatchIds?: (string | number)[];
  /** Callback al cambiar los IDs seleccionados en el lote */
  onSelectedBatchIdsChange?: (ids: (string | number)[]) => void;
  /** Conjunto controlado de IDs expandidos (e.g. expandedRowIds de SplitLayout) */
  controlledExpandedIds?: ReadonlySet<string | number>;
  /** Callback al cambiar los IDs expandidos controlados */
  onControlledExpandedIdsChange?: (ids: ReadonlySet<string | number>) => void;
}

export interface UseItemTreeSelectionResult<T> {
  /** Elemento seleccionado activo */
  selectedItem: T | null;
  /** Índice del elemento seleccionado dentro de la lista visible (-1 si no hay selección) */
  selectedIndex: number;
  /** Lista aplanada de elementos visibles en el orden de navegación */
  visibleItems: T[];
  /** Mapa de nodos expandidos por clave única */
  expandedKeys: Record<string, boolean>;
  /** Setter para modificar manualmente el mapa de nodos expandidos */
  setExpandedKeys: Dispatch<SetStateAction<Record<string, boolean>>>;
  /** Selecciona un elemento directamente */
  selectItem: (item: T | null) => void;
  /** Navega al siguiente elemento visible */
  selectNext: (onNavigateNext?: (item: T) => void | Promise<void>) => Promise<void>;
  /** Navega al elemento visible anterior */
  selectPrevious: (onNavigatePrevious?: (item: T) => void | Promise<void>) => Promise<void>;
  /** Selecciona el primer elemento visible */
  selectFirst: () => void;
  /** Selecciona el último elemento visible */
  selectLast: () => void;
  /** Expande todos los nodos jerárquicos */
  expandAll: () => void;
  /** Colapsa todos los nodos jerárquicos */
  collapseAll: () => void;
  /** Alterna la expansión de un nodo específico */
  toggleExpand: (item: T) => void;
  /** Expande un nodo específico */
  expandNode: (item: T) => void;
  /** Colapsa un nodo específico */
  collapseNode: (item: T) => void;
  /** Helper para encontrar la clave única de un nodo */
  findUniqueKey: (nodes: T[], targetId: string | number) => string | null;
  /** Helper para recolectar todas las claves únicas */
  collectAllUniqueKeys: (nodes: T[], key?: string) => string[];
  /** Verifica si un nodo está visualmente expandido */
  isNodeExpanded: (item: T) => boolean;
  /** Encuentra el nodo padre de un elemento en la jerarquía */
  findParent: (item: T) => T | null;
  /** Obtiene los hijos de un nodo */
  getNodeChildren: (item: T) => readonly T[] | undefined;
  /** Indica si hay un elemento anterior en la lista visible */
  hasPrevious: boolean;
  /** Indica si hay un elemento siguiente en la lista visible */
  hasNext: boolean;

  /* ─── Batch Multi-Selection (Zero Overhead when disabled) ────────── */
  /** IDs seleccionados en el lote */
  selectedBatchIds: (string | number)[];
  /** Set de IDs seleccionados para verificaciones O(1) */
  selectedBatchSet: Set<string | number>;
  /** Elementos completos seleccionados en el lote */
  selectedBatchItems: T[];
  /** Cantidad de elementos seleccionados en el lote */
  selectedBatchCount: number;
  /** Indica si un elemento o ID está seleccionado en el lote */
  isBatchSelected: (itemOrId: T | string | number) => boolean;
  /** Alterna la selección de un elemento o ID en el lote */
  toggleBatchSelect: (itemOrId: T | string | number) => void;
  /** Selecciona todos los elementos visibles actuales en el lote */
  selectBatchAll: () => void;
  /** Limpia toda la selección del lote */
  clearBatchSelection: () => void;
  /** Establece directamente la lista de IDs seleccionados */
  setSelectedBatchIds: (ids: (string | number)[] | ((prev: (string | number)[]) => (string | number)[])) => void;
  /** Indica si todos los elementos visibles están seleccionados */
  isAllBatchSelected: boolean;
  /** Indica si al menos un elemento visible está seleccionado */
  isSomeBatchSelected: boolean;
}

/**
 * Capa 1 (Pura de Datos / Estado): Hook agnóstico para gestionar selección
 * y jerarquías de árbol en memoria sin atarse a eventos de teclado.
 */
export function useItemTreeSelection<T>({
  items,
  getItemId,
  childKey,
  getChildren,
  selectedItem: controlledSelected,
  onSelectedItemChange,
  traverseAllHierarchy = false,
  enableMultiSelection = false,
  selectedBatchIds: controlledBatchIds,
  defaultSelectedBatchIds,
  onSelectedBatchIdsChange,
  controlledExpandedIds,
  onControlledExpandedIdsChange,
}: UseItemTreeSelectionOptions<T>): UseItemTreeSelectionResult<T> {
  const [internalSelected, setInternalSelected] = useState<T | null>(null);
  const [internalBatchIds, setInternalBatchIds] = useState<(string | number)[]>(() => defaultSelectedBatchIds ?? []);
  const [expandedKeys, setExpandedKeys] = useState<Record<string, boolean>>({});

  const selectedItem = controlledSelected !== undefined ? controlledSelected : internalSelected;

  const selectItem = useCallback(
    (item: T | null) => {
      setInternalSelected(item);
      if (onSelectedItemChange) {
        onSelectedItemChange(item);
      }
    },
    [onSelectedItemChange]
  );

  const collectAllUniqueKeys = useCallback(
    (nodes: T[], key?: string, parentPath: (string | number)[] = []): string[] => {
      const acc: string[] = [];
      const recurse = (currentNodes: T[], path: (string | number)[]) => {
        for (let i = 0; i < currentNodes.length; i++) {
          const node = currentNodes[i];
          const currentPath = [...path, i];
          const nodeChilds = getChildren ? getChildren(node) : (key ? (node as Record<string, any>)[key] : undefined);
          if (Array.isArray(nodeChilds) && nodeChilds.length > 0) {
            const rowId = getItemId(node);
            const uniqueKey = getChildren ? String(rowId) : `${rowId}_${currentPath.join('-')}`;
            acc.push(uniqueKey);
            recurse(nodeChilds as T[], currentPath);
          }
        }
      };
      recurse(nodes, parentPath);
      return acc;
    },
    [getItemId, getChildren]
  );

  const findUniqueKey = useCallback(
    (nodes: T[], targetId: string | number, path: (string | number)[] = []): string | null => {
      for (let i = 0; i < nodes.length; i++) {
        const node = nodes[i];
        const rowId = getItemId(node);
        const currentPath = [...path, i];
        const uniqueKey = getChildren ? String(rowId) : `${rowId}_${currentPath.join('-')}`;
        if (rowId === targetId) {
          return uniqueKey;
        }
        const children = getChildren ? getChildren(node) : (node as Record<string, any>)[childKey!];
        if (Array.isArray(children) && children.length > 0) {
          const found = findUniqueKey(children as T[], targetId, currentPath);
          if (found) return found;
        }
      }
      return null;
    },
    [getItemId, childKey, getChildren]
  );

  // Estado efectivo de expansión: controlledExpandedIds tiene prioridad sobre expandedKeys interno
  const effectiveExpandedState: Record<string, boolean> | ReadonlySet<string | number> =
    controlledExpandedIds ?? expandedKeys;

  const visibleItems = useMemo(() => {
    if (traverseAllHierarchy && (childKey || getChildren)) {
      return flattenHierarchyNodes(items, childKey, getChildren);
    }
    if (childKey || getChildren) {
      return flattenVisibleHierarchyNodes(items, childKey, effectiveExpandedState, getItemId, getChildren);
    }
    return items || [];
  }, [items, childKey, getChildren, traverseAllHierarchy, effectiveExpandedState, getItemId]);

  const selectedIndex = useMemo(() => {
    if (!selectedItem || !visibleItems || visibleItems.length === 0) return -1;
    const selectedId = getItemId(selectedItem);
    return visibleItems.findIndex((item) => getItemId(item) === selectedId);
  }, [selectedItem, visibleItems, getItemId]);

  const hasPrevious = selectedIndex > 0;
  const hasNext = selectedIndex >= 0 && selectedIndex < visibleItems.length - 1;

  const selectFirst = useCallback(() => {
    if (visibleItems.length > 0) {
      selectItem(visibleItems[0]);
    }
  }, [visibleItems, selectItem]);

  const selectLast = useCallback(() => {
    if (visibleItems.length > 0) {
      selectItem(visibleItems[visibleItems.length - 1]);
    }
  }, [visibleItems, selectItem]);

  const selectNext = useCallback(
    async (onNavigateNext?: (item: T) => void | Promise<void>) => {
      if (selectedIndex < 0) {
        selectFirst();
        return;
      }
      if (selectedIndex < visibleItems.length - 1) {
        const nextItem = visibleItems[selectedIndex + 1];
        if (nextItem) {
          if (onNavigateNext) {
            await onNavigateNext(nextItem);
          } else {
            selectItem(nextItem);
          }
        }
      }
    },
    [selectedIndex, visibleItems, selectFirst, selectItem]
  );

  const selectPrevious = useCallback(
    async (onNavigatePrevious?: (item: T) => void | Promise<void>) => {
      if (selectedIndex < 0) {
        selectFirst();
        return;
      }
      if (selectedIndex > 0) {
        const prevItem = visibleItems[selectedIndex - 1];
        if (prevItem) {
          if (onNavigatePrevious) {
            await onNavigatePrevious(prevItem);
          } else {
            selectItem(prevItem);
          }
        }
      }
    },
    [selectedIndex, visibleItems, selectFirst, selectItem]
  );

  // ── Helpers de jerarquía ─────────────────────────────────────────────────

  /** Obtiene los hijos de un nodo */
  const getNodeChildren = useCallback(
    (item: T): readonly T[] | undefined => {
      return getChildren ? getChildren(item) : (childKey ? (item as any)[childKey] : undefined);
    },
    [getChildren, childKey]
  );

  /** Verifica si un nodo está expandido usando el estado efectivo */
  const isNodeExpanded = useCallback(
    (item: T): boolean => {
      const id = getItemId(item);
      const key = getChildren ? String(id) : findUniqueKey(items, id);
      if (!key) return false;
      if (controlledExpandedIds !== undefined) {
        return controlledExpandedIds.has(key) || controlledExpandedIds.has(id);
      }
      return Boolean(expandedKeys[key]);
    },
    [getItemId, getChildren, findUniqueKey, items, controlledExpandedIds, expandedKeys]
  );

  /** Encuentra el nodo padre de un elemento en la jerarquía */
  const findParent = useCallback(
    (item: T): T | null => {
      const targetId = getItemId(item);
      function search(nodes: readonly T[], parent: T | null): T | null {
        for (const node of nodes) {
          if (getItemId(node) === targetId) return parent;
          const ch = getChildren ? getChildren(node) : (childKey ? (node as any)[childKey] : undefined);
          if (Array.isArray(ch) && ch.length > 0) {
            const found = search(ch, node);
            if (found !== null) return found;
          }
        }
        return null;
      }
      return search(items, null);
    },
    [items, getItemId, getChildren, childKey]
  );

  // ── Expansión / colapso ─────────────────────────────────────────────────

  const expandAll = useCallback(() => {
    if ((!childKey && !getChildren) || !items) return;
    const allKeys = collectAllUniqueKeys(items, childKey);
    if (controlledExpandedIds !== undefined && onControlledExpandedIdsChange) {
      onControlledExpandedIdsChange(new Set(allKeys));
    } else {
      const nextState: Record<string, boolean> = {};
      for (const key of allKeys) nextState[key] = true;
      setExpandedKeys(nextState);
    }
  }, [childKey, getChildren, items, collectAllUniqueKeys, controlledExpandedIds, onControlledExpandedIdsChange]);

  const collapseAll = useCallback(() => {
    if (controlledExpandedIds !== undefined && onControlledExpandedIdsChange) {
      onControlledExpandedIdsChange(new Set());
    } else {
      setExpandedKeys({});
    }
  }, [controlledExpandedIds, onControlledExpandedIdsChange]);

  const expandNode = useCallback(
    (item: T) => {
      if (!childKey && !getChildren) return;
      const children = getChildren ? getChildren(item) : (item as Record<string, any>)[childKey!];
      if (!Array.isArray(children) || children.length === 0) return;
      const id = getItemId(item);
      const key = getChildren ? String(id) : findUniqueKey(items, id);
      if (!key) return;

      if (controlledExpandedIds !== undefined && onControlledExpandedIdsChange) {
        if (!controlledExpandedIds.has(key)) {
          const next = new Set(controlledExpandedIds);
          next.add(key);
          onControlledExpandedIdsChange(next);
        }
        return;
      }
      if (!expandedKeys[key]) {
        setExpandedKeys((prev) => ({ ...prev, [key]: true }));
      }
    },
    [childKey, getChildren, getItemId, findUniqueKey, items, controlledExpandedIds, onControlledExpandedIdsChange, expandedKeys]
  );

  const collapseNode = useCallback(
    (item: T) => {
      if (!childKey && !getChildren) return;
      const children = getChildren ? getChildren(item) : (item as Record<string, any>)[childKey!];
      if (!Array.isArray(children) || children.length === 0) return;
      const id = getItemId(item);
      const key = getChildren ? String(id) : findUniqueKey(items, id);
      if (!key) return;

      if (controlledExpandedIds !== undefined && onControlledExpandedIdsChange) {
        if (controlledExpandedIds.has(key)) {
          const next = new Set(controlledExpandedIds);
          next.delete(key);
          onControlledExpandedIdsChange(next);
        }
        return;
      }
      if (expandedKeys[key]) {
        setExpandedKeys((prev) => ({ ...prev, [key]: false }));
      }
    },
    [childKey, getChildren, getItemId, findUniqueKey, items, controlledExpandedIds, onControlledExpandedIdsChange, expandedKeys]
  );

  const toggleExpand = useCallback(
    (item: T) => {
      if (!childKey && !getChildren) return;
      const children = getChildren ? getChildren(item) : (item as Record<string, any>)[childKey!];
      if (!Array.isArray(children) || children.length === 0) return;
      const id = getItemId(item);
      const key = getChildren ? String(id) : findUniqueKey(items, id);
      if (!key) return;

      if (controlledExpandedIds !== undefined && onControlledExpandedIdsChange) {
        const next = new Set(controlledExpandedIds);
        if (next.has(key)) {
          next.delete(key);
        } else {
          next.add(key);
        }
        onControlledExpandedIdsChange(next);
        return;
      }
      setExpandedKeys((prev) => ({
        ...prev,
        [key]: !prev[key],
      }));
    },
    [childKey, getChildren, getItemId, findUniqueKey, items, controlledExpandedIds, onControlledExpandedIdsChange]
  );

  /* ─── Batch Multi-Selection Logic (Zero Overhead when disabled) ─── */
  const selectedBatchIds = useMemo(() => {
    if (!enableMultiSelection) return EMPTY_BATCH_IDS;
    return controlledBatchIds !== undefined ? controlledBatchIds : internalBatchIds;
  }, [enableMultiSelection, controlledBatchIds, internalBatchIds]);

  const selectedBatchSet = useMemo(() => {
    if (!enableMultiSelection || selectedBatchIds.length === 0) return EMPTY_BATCH_SET;
    return new Set<string | number>(selectedBatchIds);
  }, [enableMultiSelection, selectedBatchIds]);

  const updateBatchIds = useCallback(
    (updater: (string | number)[] | ((prev: (string | number)[]) => (string | number)[])) => {
      const nextIds = typeof updater === 'function' ? updater(selectedBatchIds) : updater;
      if (controlledBatchIds === undefined) {
        setInternalBatchIds(nextIds);
      }
      onSelectedBatchIdsChange?.(nextIds);
    },
    [controlledBatchIds, onSelectedBatchIdsChange, selectedBatchIds]
  );

  const isBatchSelected = useCallback(
    (itemOrId: T | string | number) => {
      if (!enableMultiSelection) return false;
      const id = typeof itemOrId === 'object' && itemOrId !== null ? getItemId(itemOrId) : (itemOrId as string | number);
      return selectedBatchSet.has(id);
    },
    [enableMultiSelection, getItemId, selectedBatchSet]
  );

  const toggleBatchSelect = useCallback(
    (itemOrId: T | string | number) => {
      if (!enableMultiSelection) return;
      const id = typeof itemOrId === 'object' && itemOrId !== null ? getItemId(itemOrId) : (itemOrId as string | number);
      updateBatchIds((prev) => {
        const set = new Set(prev);
        if (set.has(id)) {
          set.delete(id);
        } else {
          set.add(id);
        }
        return Array.from(set);
      });
    },
    [enableMultiSelection, getItemId, updateBatchIds]
  );

  const selectBatchAll = useCallback(() => {
    if (!enableMultiSelection) return;
    const allVisibleIds = visibleItems.map((it) => getItemId(it));
    updateBatchIds(allVisibleIds);
  }, [enableMultiSelection, visibleItems, getItemId, updateBatchIds]);

  const clearBatchSelection = useCallback(() => {
    if (!enableMultiSelection) return;
    updateBatchIds([]);
  }, [enableMultiSelection, updateBatchIds]);

  const selectedBatchItems = useMemo(() => {
    if (!enableMultiSelection || selectedBatchIds.length === 0) return [];
    return visibleItems.filter((it) => selectedBatchSet.has(getItemId(it)));
  }, [enableMultiSelection, selectedBatchIds, visibleItems, selectedBatchSet, getItemId]);

  const selectedBatchCount = enableMultiSelection ? selectedBatchIds.length : 0;

  const isAllBatchSelected = useMemo(() => {
    if (!enableMultiSelection || visibleItems.length === 0) return false;
    return visibleItems.every((it) => selectedBatchSet.has(getItemId(it)));
  }, [enableMultiSelection, visibleItems, selectedBatchSet, getItemId]);

  const isSomeBatchSelected = useMemo(() => {
    if (!enableMultiSelection || visibleItems.length === 0) return false;
    return visibleItems.some((it) => selectedBatchSet.has(getItemId(it)));
  }, [enableMultiSelection, visibleItems, selectedBatchSet, getItemId]);

  return {
    selectedItem,
    selectedIndex,
    visibleItems,
    expandedKeys,
    setExpandedKeys,
    selectItem,
    selectNext,
    selectPrevious,
    selectFirst,
    selectLast,
    expandAll,
    collapseAll,
    toggleExpand,
    expandNode,
    collapseNode,
    findUniqueKey,
    collectAllUniqueKeys,
    isNodeExpanded,
    findParent,
    getNodeChildren,
    hasPrevious,
    hasNext,
    selectedBatchIds,
    selectedBatchSet,
    selectedBatchItems,
    selectedBatchCount,
    isBatchSelected,
    toggleBatchSelect,
    selectBatchAll,
    clearBatchSelection,
    setSelectedBatchIds: updateBatchIds,
    isAllBatchSelected,
    isSomeBatchSelected,
  };
}

export interface UseItemTreeKeyboardNavigationOptions<T> extends UseKeyboardShortcutsOptions {
  selection: UseItemTreeSelectionResult<T>;
  onAction?: (item: T) => void | Promise<void>;
  onEdit?: (item: T) => void | Promise<void>;
  onNavigateNext?: (item: T) => void | Promise<void>;
  onNavigatePrevious?: (item: T) => void | Promise<void>;
  /** Si debe omitir el manejo de flechas y barra espaciadora (ej: cuando DataTable gestiona la navegación jerárquica) */
  disableArrowNavigation?: boolean;
}

/**
 * Capa 2 / Integrador: Vincula la selección de un árbol de datos con atajos de teclado.
 */
export function useItemTreeKeyboardNavigation<T>({
  selection,
  enabled = true,
  ignoreFormInputs = true,
  ignoreWhenDialogOpen = true,
  onAction,
  onEdit,
  onNavigateNext,
  onNavigatePrevious,
  disableArrowNavigation = false,
}: UseItemTreeKeyboardNavigationOptions<T>) {
  const {
    selectedItem,
    visibleItems,
    selectItem,
    selectFirst,
    selectNext,
    selectPrevious,
    expandAll,
    collapseAll,
    expandNode,
    collapseNode,
    toggleExpand,
    isNodeExpanded,
    findParent,
    getNodeChildren,
  } = selection;

  useKeyboardShortcuts(
    useMemo(
      () => ({
        ...(disableArrowNavigation
          ? {}
          : {
              'Alt+ArrowDown': () => {
                if (!visibleItems || visibleItems.length === 0) return;
                void selectNext(onNavigateNext);
              },
              'Alt+ArrowUp': () => {
                if (!visibleItems || visibleItems.length === 0) return;
                void selectPrevious(onNavigatePrevious);
              },
              ArrowDown: () => {
                if (!visibleItems || visibleItems.length === 0) return;
                if (selectedItem === null) {
                  selectFirst();
                } else {
                  void selectNext(onNavigateNext);
                }
              },
              ArrowUp: () => {
                if (!visibleItems || visibleItems.length === 0) return;
                if (selectedItem === null) {
                  selectFirst();
                } else {
                  void selectPrevious(onNavigatePrevious);
                }
              },
              ArrowRight: () => {
                if (selectedItem === null) {
                  return;
                }
                const children = getNodeChildren(selectedItem);
                const hasChildren = Array.isArray(children) && children.length > 0;
                if (!hasChildren) return;

                if (!isNodeExpanded(selectedItem)) {
                  // Nodo cerrado → expandir
                  expandNode(selectedItem);
                } else {
                  // Nodo abierto → entrar al primer hijo
                  selectItem(children[0]);
                }
              },
              ArrowLeft: () => {
                if (selectedItem === null) {
                  return;
                }
                const children = getNodeChildren(selectedItem);
                const hasChildren = Array.isArray(children) && children.length > 0;

                if (hasChildren && isNodeExpanded(selectedItem)) {
                  // Nodo abierto → colapsar
                  collapseNode(selectedItem);
                } else {
                  // Nodo cerrado o hoja → navegar al padre
                  const parent = findParent(selectedItem);
                  if (parent) {
                    selectItem(parent);
                  }
                }
              },

              ' ': () => {
                if (selectedItem) {
                  toggleExpand(selectedItem);
                }
              },
            }),
        Enter: () => {
          if (selectedItem && onAction) {
            void onAction(selectedItem);
          }
        },
        e: () => {
          if (selectedItem && onEdit) {
            void onEdit(selectedItem);
          }
        },
        E: () => {
          if (selectedItem && onEdit) {
            void onEdit(selectedItem);
          }
        },
      }),
      [
        disableArrowNavigation,
        visibleItems,
        selectedItem,
        selectItem,
        selectFirst,
        selectNext,
        selectPrevious,
        expandAll,
        collapseAll,
        expandNode,
        collapseNode,
        toggleExpand,
        isNodeExpanded,
        findParent,
        getNodeChildren,
        onAction,
        onEdit,
        onNavigateNext,
        onNavigatePrevious,
      ]
    ),
    {
      enabled,
      ignoreFormInputs,
      ignoreWhenDialogOpen,
    }
  );
}
