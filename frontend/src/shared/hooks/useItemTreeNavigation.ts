import { useCallback, useMemo, useState, type Dispatch, type SetStateAction } from 'react';
import { useKeyboardShortcuts } from './useKeyboardShortcuts';

/**
 * Aplana una estructura jerárquica de forma completa (incondicional).
 */
export function flattenHierarchyNodes<T>(items: T[], childKey?: string): T[] {
  if (!childKey || !items || items.length === 0) return items || [];
  const result: T[] = [];
  function traverse(nodes: T[]) {
    for (const node of nodes) {
      result.push(node);
      const children = (node as any)[childKey!];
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
  expandedKeys: Record<string, boolean>,
  getItemId: (item: T) => string | number
): T[] {
  if (!childKey || !items || items.length === 0) return items || [];
  const result: T[] = [];

  function traverse(nodes: T[], path: (string | number)[]) {
    for (let i = 0; i < nodes.length; i++) {
      const node = nodes[i];
      result.push(node);

      const id = getItemId(node);
      const currentPath = [...path, i];
      const uniqueKey = `${id}_${currentPath.join('-')}`;

      const children = (node as any)[childKey!];
      const hasChildren = Array.isArray(children) && children.length > 0;
      const isExpanded = Boolean(expandedKeys[uniqueKey]);

      if (hasChildren && isExpanded) {
        traverse(children, currentPath);
      }
    }
  }
  traverse(items, []);
  return result;
}

export interface UseItemTreeNavigationOptions<T> {
  /** Colección de elementos raíz (planos o jerárquicos) */
  items: T[];
  /** Función pura para obtener el identificador único de un elemento */
  getItemId: (item: T) => string | number;
  /** Propiedad para acceder a los hijos en estructuras jerárquicas (opcional) */
  childKey?: string;
  /** Elemento actualmente seleccionado (controlado o no controlado) */
  selectedItem?: T | null;
  /** Callback al cambiar el elemento seleccionado */
  onSelectedItemChange?: (item: T | null) => void;
  /** Si la navegación por teclado está habilitada (default: true) */
  enabled?: boolean;
  /** Si debe ignorar entradas de formulario (default: true) */
  ignoreFormInputs?: boolean;
  /** Si debe ignorar modales/diálogos abiertos (default: true) */
  ignoreWhenDialogOpen?: boolean;
  /** Callback al presionar Enter sobre el elemento seleccionado */
  onAction?: (item: T) => void | Promise<void>;
  /** Callback al presionar E/e (editar) sobre el elemento seleccionado */
  onEdit?: (item: T) => void | Promise<void>;
  /** Hook opcional ejecutado al avanzar al siguiente elemento */
  onNavigateNext?: (item: T) => void | Promise<void>;
  /** Hook opcional ejecutado al retroceder al elemento anterior */
  onNavigatePrevious?: (item: T) => void | Promise<void>;
  /** Si debe atravesar recursivamente en profundidad (ej: pantalla completa) o solo visibles */
  traverseAllHierarchy?: boolean;
}

export interface UseItemTreeNavigationResult<T> {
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
  selectNext: () => void | Promise<void>;
  /** Navega al elemento visible anterior */
  selectPrevious: () => void | Promise<void>;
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
  /** Indica si hay un elemento anterior en la lista visible */
  hasPrevious: boolean;
  /** Indica si hay un elemento siguiente en la lista visible */
  hasNext: boolean;
}

/**
 * Hook genérico y desacoplado (SOLID) para gestión de selección,
 * expansión de árboles jerárquicos y navegación por teclado en listas, sidebars, menús y grillas.
 */
export function useItemTreeNavigation<T>({
  items,
  getItemId,
  childKey,
  selectedItem: controlledSelected,
  onSelectedItemChange,
  enabled = true,
  ignoreFormInputs = true,
  ignoreWhenDialogOpen = true,
  onAction,
  onEdit,
  onNavigateNext,
  onNavigatePrevious,
  traverseAllHierarchy = false,
}: UseItemTreeNavigationOptions<T>): UseItemTreeNavigationResult<T> {
  const [internalSelected, setInternalSelected] = useState<T | null>(null);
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

  // Recolecta todas las claves únicas para expandAll
  const collectAllUniqueKeys = useCallback(
    (nodes: T[], key: string, parentPath: (string | number)[] = []): string[] => {
      const acc: string[] = [];
      const recurse = (currentNodes: T[], path: (string | number)[]) => {
        for (let i = 0; i < currentNodes.length; i++) {
          const node = currentNodes[i];
          const currentPath = [...path, i];
          const nodeChilds = (node as Record<string, any>)[key];
          if (Array.isArray(nodeChilds) && nodeChilds.length > 0) {
            const rowId = getItemId(node);
            const uniqueKey = `${rowId}_${currentPath.join('-')}`;
            acc.push(uniqueKey);
            recurse(nodeChilds, currentPath);
          }
        }
      };
      recurse(nodes, parentPath);
      return acc;
    },
    [getItemId]
  );

  // Encuentra la clave única de un nodo dado su ID
  const findUniqueKey = useCallback(
    (nodes: T[], targetId: string | number, path: (string | number)[] = []): string | null => {
      for (let i = 0; i < nodes.length; i++) {
        const node = nodes[i];
        const rowId = getItemId(node);
        const currentPath = [...path, i];
        const uniqueKey = `${rowId}_${currentPath.join('-')}`;
        if (rowId === targetId) {
          return uniqueKey;
        }
        const children = (node as Record<string, any>)[childKey!];
        if (Array.isArray(children) && children.length > 0) {
          const found = findUniqueKey(children, targetId, currentPath);
          if (found) return found;
        }
      }
      return null;
    },
    [getItemId, childKey]
  );

  // Lista de elementos visibles navegables
  const visibleItems = useMemo(() => {
    if (traverseAllHierarchy && childKey) {
      return flattenHierarchyNodes(items, childKey);
    }
    if (childKey) {
      return flattenVisibleHierarchyNodes(items, childKey, expandedKeys, getItemId);
    }
    return items || [];
  }, [items, childKey, traverseAllHierarchy, expandedKeys, getItemId]);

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

  const selectNext = useCallback(async () => {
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
  }, [selectedIndex, visibleItems, selectFirst, selectItem, onNavigateNext]);

  const selectPrevious = useCallback(async () => {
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
  }, [selectedIndex, visibleItems, selectFirst, selectItem, onNavigatePrevious]);

  const expandAll = useCallback(() => {
    if (!childKey || !items) return;
    const allKeys = collectAllUniqueKeys(items, childKey);
    const nextState: Record<string, boolean> = {};
    for (const key of allKeys) nextState[key] = true;
    setExpandedKeys(nextState);
  }, [childKey, items, collectAllUniqueKeys]);

  const collapseAll = useCallback(() => {
    setExpandedKeys({});
  }, []);

  const toggleExpand = useCallback(
    (item: T) => {
      if (!childKey) return;
      const children = (item as Record<string, any>)[childKey];
      if (!Array.isArray(children) || children.length === 0) return;
      const id = getItemId(item);
      const key = findUniqueKey(items, id);
      if (key) {
        setExpandedKeys((prev) => ({ ...prev, [key]: !prev[key] }));
      }
    },
    [childKey, getItemId, findUniqueKey, items]
  );

  // Registro de atajos de teclado
  useKeyboardShortcuts(
    useMemo(
      () => ({
        ArrowDown: () => {
          if (!visibleItems || visibleItems.length === 0) return;
          if (selectedItem === null) {
            selectFirst();
          } else {
            void selectNext();
          }
        },
        ArrowUp: () => {
          if (!visibleItems || visibleItems.length === 0) return;
          if (selectedItem === null) {
            selectFirst();
          } else {
            void selectPrevious();
          }
        },
        ArrowRight: () => {
          if (!childKey || !items || items.length === 0 || selectedItem === null) return;
          const children = (selectedItem as Record<string, any>)[childKey];
          if (!Array.isArray(children) || children.length === 0) return;
          const selectedId = getItemId(selectedItem);
          const key = findUniqueKey(items, selectedId);
          if (key && !expandedKeys[key]) {
            setExpandedKeys((prev) => ({ ...prev, [key]: true }));
          }
        },
        ArrowLeft: () => {
          if (!childKey || !items || items.length === 0 || selectedItem === null) return;
          const children = (selectedItem as Record<string, any>)[childKey];
          if (!Array.isArray(children) || children.length === 0) return;
          const selectedId = getItemId(selectedItem);
          const key = findUniqueKey(items, selectedId);
          if (key && expandedKeys[key]) {
            setExpandedKeys((prev) => ({ ...prev, [key]: false }));
          }
        },

        ' ': () => {
          if (selectedItem) {
            toggleExpand(selectedItem);
          }
        },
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
        visibleItems,
        selectedItem,
        childKey,
        items,
        expandedKeys,
        getItemId,
        findUniqueKey,
        expandAll,
        collapseAll,
        toggleExpand,
        selectFirst,
        selectNext,
        selectPrevious,
        onAction,
        onEdit,
      ]
    ),
    {
      enabled,
      ignoreFormInputs,
      ignoreWhenDialogOpen,
    }
  );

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
    hasPrevious,
    hasNext,
  };
}

export default useItemTreeNavigation;
