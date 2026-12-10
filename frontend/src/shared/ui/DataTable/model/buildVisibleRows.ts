import type { DataTableRowGrouping, VisibleDataRow, VisibleGroupRow, VisibleRow } from '../DataTable.types';

export interface BuildVisibleRowsParams<T> {
  rows: readonly T[];
  getRowId: (row: T) => string | number;
  getChildren?: (row: T) => readonly T[] | undefined;
  isExpanded: (hierarchicalKey: string, rowId: string | number) => boolean;
  rowGrouping?: DataTableRowGrouping<T>;
  collapsedGroups: ReadonlySet<string>;
}

interface FlattenTreeParams<T> {
  nodes: readonly T[];
  depth: number;
  parentKey?: string;
  groupType?: string;
  getRowId: (row: T) => string | number;
  getChildren?: (row: T) => readonly T[] | undefined;
  isExpanded: (hierarchicalKey: string, rowId: string | number) => boolean;
  output: VisibleRow<T>[];
}

function flattenTree<T>({
  nodes,
  depth,
  parentKey,
  groupType,
  getRowId,
  getChildren,
  isExpanded,
  output,
}: FlattenTreeParams<T>): void {
  for (let index = 0; index < nodes.length; index++) {
    const item = nodes[index];
    const rowId = getRowId(item);
    const key = parentKey !== undefined
      ? `${parentKey}/c_${index}_${String(rowId)}`
      : groupType !== undefined
        ? `g_${groupType}/r_${index}_${String(rowId)}`
        : `r_${index}_${String(rowId)}`;

    const children = getChildren ? getChildren(item) : undefined;
    const hasChildren = Array.isArray(children) && children.length > 0;
    const expanded = hasChildren && isExpanded(key, rowId);

    const dataRow: VisibleDataRow<T> = {
      kind: 'data',
      key,
      rowId,
      item,
      depth,
      parentKey,
      hasChildren,
      isExpanded: expanded,
      groupType,
    };

    output.push(dataRow);

    if (hasChildren && expanded && children) {
      flattenTree({
        nodes: children,
        depth: depth + 1,
        parentKey: key,
        groupType,
        getRowId,
        getChildren,
        isExpanded,
        output,
      });
    }
  }
}

/**
 * Función pura que convierte una colección de datos, opcionalmente agrupada y/o jerárquica,
 * en una lista unidimensional de filas visibles para el viewport.
 */
export function buildVisibleRows<T>({
  rows,
  getRowId,
  getChildren,
  isExpanded,
  rowGrouping,
  collapsedGroups,
}: BuildVisibleRowsParams<T>): VisibleRow<T>[] {
  const visibleRows: VisibleRow<T>[] = [];

  if (!rows || rows.length === 0) {
    return visibleRows;
  }

  // Caso sin agrupamiento: solo aplanado de árbol plano o jerárquico
  if (!rowGrouping) {
    flattenTree({
      nodes: rows,
      depth: 0,
      getRowId,
      getChildren,
      isExpanded,
      output: visibleRows,
    });
    return visibleRows;
  }

  // Caso con agrupamiento: clasificar por tipo
  const rowsByType = new Map<string, T[]>();
  for (let i = 0; i < rows.length; i++) {
    const row = rows[i];
    const type = String(rowGrouping.getRowType(row));
    const list = rowsByType.get(type);
    if (list) {
      list.push(row);
    } else {
      rowsByType.set(type, [row]);
    }
  }

  const declaredTypes = new Set<string>();

  // Procesar grupos declarados en el orden especificado
  for (const definition of rowGrouping.groups) {
    const type = String(definition.type);
    if (declaredTypes.has(type)) continue;
    declaredTypes.add(type);

    const groupRows = rowsByType.get(type);
    if (!groupRows || groupRows.length === 0) continue;

    const isCollapsed = collapsedGroups.has(type);
    const collapsible = rowGrouping.collapsible !== false;

    const groupRow: VisibleGroupRow<T> = {
      kind: 'group',
      key: `group_${type}`,
      groupId: type,
      groupType: type,
      title: definition.title,
      icon: definition.icon,
      backgroundClassName: definition.backgroundClassName,
      collapsed: isCollapsed,
      collapsible,
      showCount: rowGrouping.showCount,
      hideGroupChevron: rowGrouping.hideGroupChevron,
      rowCount: groupRows.length,
      rows: groupRows,
    };

    visibleRows.push(groupRow);

    if (!isCollapsed) {
      flattenTree({
        nodes: groupRows,
        depth: 0,
        groupType: type,
        getRowId,
        getChildren,
        isExpanded,
        output: visibleRows,
      });
    }
  }

  // Grupos residuales de tipos no declarados expresamente
  for (const [type, groupRows] of rowsByType) {
    if (declaredTypes.has(type)) continue;
    if (!groupRows || groupRows.length === 0) continue;

    const isCollapsed = collapsedGroups.has(type);
    const collapsible = rowGrouping.collapsible !== false;

    const fallbackGroupRow: VisibleGroupRow<T> = {
      kind: 'group',
      key: `group_${type}`,
      groupId: type,
      groupType: type,
      title: type || 'Otros',
      collapsed: isCollapsed,
      collapsible,
      showCount: rowGrouping.showCount,
      hideGroupChevron: rowGrouping.hideGroupChevron,
      rowCount: groupRows.length,
      rows: groupRows,
    };

    visibleRows.push(fallbackGroupRow);

    if (!isCollapsed) {
      flattenTree({
        nodes: groupRows,
        depth: 0,
        groupType: type,
        getRowId,
        getChildren,
        isExpanded,
        output: visibleRows,
      });
    }
  }

  return visibleRows;
}
