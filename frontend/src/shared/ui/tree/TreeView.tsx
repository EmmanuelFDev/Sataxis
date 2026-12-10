import { type ReactNode, useMemo } from 'react';

export interface TreeViewClassNames {
  tree?: string;
  item?: string;
  row?: string;
  selectedRow?: string;
  expandButton?: string;
  openExpandButton?: string;
  closedExpandButton?: string;
  expandSpacer?: string;
  selectButton?: string;
}

export interface TreeViewProps<T> {
  items: readonly T[];
  expandedKeys: ReadonlySet<string>;
  selectedKey?: string;
  getKey: (item: T) => string;
  getChildren: (item: T) => readonly T[];
  renderLabel: (item: T) => ReactNode;
  getLabel: (item: T) => string;
  onToggle: (item: T) => void;
  onSelect: (item: T) => void;
  onOpen?: (item: T) => void;
  indent?: number;
  baseIndent?: number;
  classNames?: TreeViewClassNames;
}

export interface VisibleTreeItem<T> {
  item: T;
  key: string;
  depth: number;
  hasChildren: boolean;
  expanded: boolean;
}

export function flattenVisibleTree<T>(
  roots: readonly T[],
  expandedKeys: ReadonlySet<string>,
  getKey: (item: T) => string,
  getChildren: (item: T) => readonly T[],
): VisibleTreeItem<T>[] {
  const visible: VisibleTreeItem<T>[] = [];
  const stack = [...roots].reverse().map(item => ({ item, depth: 0 }));

  while (stack.length) {
    const current = stack.pop();
    if (!current) break;
    const key = getKey(current.item);
    const children = getChildren(current.item);
    const hasChildren = children.length > 0;
    const expanded = hasChildren && expandedKeys.has(key);
    visible.push({ item: current.item, key, depth: current.depth, hasChildren, expanded });

    if (expanded) {
      for (let index = children.length - 1; index >= 0; index -= 1) {
        stack.push({ item: children[index], depth: current.depth + 1 });
      }
    }
  }

  return visible;
}

export function TreeView<T>({
  items,
  expandedKeys,
  selectedKey = '',
  getKey,
  getChildren,
  renderLabel,
  getLabel,
  onToggle,
  onSelect,
  onOpen,
  indent = 18,
  baseIndent = 8,
  classNames = {},
}: TreeViewProps<T>) {
  const visibleItems = useMemo(
    () => flattenVisibleTree(items, expandedKeys, getKey, getChildren),
    [expandedKeys, getChildren, getKey, items],
  );

  return (
    <div className={classNames.tree} role="tree">
      {visibleItems.map(({ item, key, depth, hasChildren, expanded }) => {
        const selected = selectedKey === key;
        const label = getLabel(item);
        return (
          <div
            className={classNames.item}
            data-open={expanded ? 'true' : 'false'}
            key={key}
            role="treeitem"
            aria-level={depth + 1}
            aria-selected={selected}
            aria-expanded={hasChildren ? expanded : undefined}
          >
            <div
              className={`${classNames.row ?? ''} ${selected ? classNames.selectedRow ?? '' : ''}`.trim()}
              style={{ paddingLeft: baseIndent + depth * indent }}
              onClick={() => onSelect(item)}
              onDoubleClick={event => {
                if (!onOpen) return;
                event.preventDefault();
                event.stopPropagation();
                onOpen(item);
              }}
            >
              {hasChildren ? (
                <button
                  type="button"
                  className={`${classNames.expandButton ?? ''} ${expanded ? classNames.openExpandButton ?? '' : classNames.closedExpandButton ?? ''}`.trim()}
                  aria-expanded={expanded}
                  aria-label={expanded ? `Cerrar ${label}` : `Abrir ${label}`}
                  onClick={event => {
                    event.preventDefault();
                    event.stopPropagation();
                    event.currentTarget.blur();
                    onToggle(item);
                  }}
                >
                  <span aria-hidden="true">{expanded ? '−' : '+'}</span>
                </button>
              ) : (
                <span className={classNames.expandSpacer} aria-hidden="true" />
              )}
              <button
                type="button"
                className={classNames.selectButton}
                title="Seleccionar nodo"
                onClick={event => {
                  event.preventDefault();
                  event.stopPropagation();
                  onSelect(item);
                }}
                onDoubleClick={event => {
                  if (!onOpen) return;
                  event.preventDefault();
                  event.stopPropagation();
                  onOpen(item);
                }}
              >
                {renderLabel(item)}
              </button>
            </div>
          </div>
        );
      })}
    </div>
  );
}
