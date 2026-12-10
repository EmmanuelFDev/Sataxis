import type { HierarchyNode } from '../domain/certificationHierarchy.types';
import type { CertificationHierarchyEngine } from '../hooks/useCertificationHierarchyEngine';

export type CertificationHierarchyTableRow =
  | { kind: 'node'; id: string; node: HierarchyNode; depth: number }
  | { kind: 'loading'; id: string; parentKey: string; depth: number }
  | { kind: 'error'; id: string; parentKey: string; message: string; depth: number }
  | {
    kind: 'loadMore';
    id: string;
    parentKey: string;
    depth: number;
  };

/**
 * Convierte el estado normalizado del motor de jerarquía en filas planas.
 * No pagina ni limita: la estrategia de presentación decide qué ventana mostrar.
 */
export function toCertificationHierarchyRows(
  engine: CertificationHierarchyEngine,
): CertificationHierarchyTableRow[] {
  const rows: CertificationHierarchyTableRow[] = [];
  const rootNodes = engine.getChildren('');

  if (engine.isRootLoading && rootNodes.length === 0) return rows;

  // Un fallo de la consulta raíz no pertenece a ninguna rama. Se muestra como
  // primera fila para que el reintento sea visible incluso cuando existe una
  // copia local de compatibilidad debajo.
  if (engine.rootError) {
    rows.push({
      kind: 'error',
      id: 'error:root',
      parentKey: '',
      message: engine.rootError,
      depth: 0,
    });
    if (rootNodes.length === 0) return rows;
  }

  function appendBranch(parentKey: string, depth: number) {
    const children = engine.getChildren(parentKey);
    const isLoading = engine.isLoading(parentKey);
    const error = engine.getError(parentKey);
    const pagination = engine.getPagination(parentKey);

    if (isLoading && children.length === 0) {
      rows.push({
        kind: 'loading',
        id: `loading:${parentKey}`,
        parentKey,
        depth,
      });
      return;
    }

    if (error) {
      rows.push({
        kind: 'error',
        id: `error:${parentKey}`,
        parentKey,
        message: error,
        depth,
      });
    }

    for (const child of children) {
      rows.push({
        kind: 'node',
        id: `node:${child.key}`,
        node: child,
        depth,
      });

      if (child.hasChildren && engine.isExpanded(child.key)) {
        appendBranch(child.key, depth + 1);
      }
    }

    if (pagination?.hasMore) {
      rows.push({
        kind: 'loadMore',
        id: `loadMore:${parentKey}`,
        parentKey,
        depth,
      });
    }
  }

  for (const root of rootNodes) {
    rows.push({
      kind: 'node',
      id: `node:${root.key}`,
      node: root,
      depth: 0,
    });

    if (root.hasChildren && engine.isExpanded(root.key)) {
      appendBranch(root.key, 1);
    }
  }

  const rootPagination = engine.getPagination('');
  if (rootPagination?.hasMore) {
    rows.push({
      kind: 'loadMore',
      id: 'loadMore:root',
      parentKey: '',
      depth: 0,
    });
  }

  return rows;
}

export interface CertificationHierarchyPage {
  rows: CertificationHierarchyTableRow[];
  page: number;
  totalBranches: number;
}

/**
 * Pagina ramas completas en lugar de cortar la secuencia plana por índice.
 * Cada unidad de página conserva sus ancestros y todos sus descendientes visibles.
 */
export function buildCertificationHierarchyPage(
  rows: readonly CertificationHierarchyTableRow[],
  page: number,
  pageSize: number,
  paginationDepth: number,
): CertificationHierarchyPage {
  const safePageSize = Math.max(1, Math.trunc(pageSize));
  const safePaginationDepth = Math.max(0, Math.trunc(paginationDepth));

  const nodeIndexesByKey = new Map<string, number>();
  rows.forEach((row, index) => {
    if (row.kind === 'node') nodeIndexesByKey.set(row.node.key, index);
  });

  const nextNodeDepthByIndex = new Map<number, number>();
  let nextNodeDepth: number | undefined;
  for (let index = rows.length - 1; index >= 0; index -= 1) {
    const row = rows[index];
    if (row?.kind !== 'node') continue;
    if (nextNodeDepth !== undefined) nextNodeDepthByIndex.set(index, nextNodeDepth);
    nextNodeDepth = row.depth;
  }

  const branchIndexes: number[] = [];
  rows.forEach((row, index) => {
    if (row.kind !== 'node' || row.depth > safePaginationDepth) return;

    if (row.depth === safePaginationDepth) {
      branchIndexes.push(index);
      return;
    }

    const nextVisibleNodeDepth = nextNodeDepthByIndex.get(index);
    const hasVisibleChild = nextVisibleNodeDepth !== undefined
      && nextVisibleNodeDepth > row.depth;

    if (!hasVisibleChild) branchIndexes.push(index);
  });

  if (branchIndexes.length === 0) {
    return { rows: [...rows], page: 1, totalBranches: 0 };
  }

  const totalPages = Math.max(1, Math.ceil(branchIndexes.length / safePageSize));
  const safePage = Math.min(Math.max(1, Math.trunc(page)), totalPages);
  const start = (safePage - 1) * safePageSize;
  const selectedBranchIndexes = branchIndexes.slice(start, start + safePageSize);
  const includedIndexes = new Set<number>();

  for (const branchIndex of selectedBranchIndexes) {
    const branch = rows[branchIndex];
    if (!branch || branch.kind !== 'node') continue;

    includedIndexes.add(branchIndex);

    let parentKey = branch.node.parentKey;
    while (parentKey) {
      const ancestorIndex = nodeIndexesByKey.get(parentKey);
      if (ancestorIndex === undefined) break;
      includedIndexes.add(ancestorIndex);
      const ancestor = rows[ancestorIndex];
      parentKey = ancestor.kind === 'node' ? ancestor.node.parentKey : null;
    }

    for (let index = branchIndex + 1; index < rows.length; index += 1) {
      const candidate = rows[index];
      if (!candidate || candidate.depth <= branch.depth) break;
      includedIndexes.add(index);
    }
  }

  // Los errores de raíz son globales a la consulta, no pertenecen a una rama
  // paginable. Deben permanecer visibles en todas las páginas.
  rows.forEach((row, index) => {
    if (row.kind === 'error' && row.parentKey === '') {
      includedIndexes.add(index);
    }
  });

  const lastBranchIndexByParent = new Map<string, number>();
  rows.forEach((row, index) => {
    if (row.kind === 'node' && row.depth === safePaginationDepth) {
      lastBranchIndexByParent.set(row.node.parentKey ?? '', index);
      return;
    }

    if (row.kind !== 'loadMore' || row.depth !== safePaginationDepth) return;
    const lastBranchIndex = lastBranchIndexByParent.get(row.parentKey);
    if (lastBranchIndex !== undefined && includedIndexes.has(lastBranchIndex)) {
      includedIndexes.add(index);
    }
  });

  return {
    rows: rows.filter((_, index) => includedIndexes.has(index)),
    page: safePage,
    totalBranches: branchIndexes.length,
  };
}
