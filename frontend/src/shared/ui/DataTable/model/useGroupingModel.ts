import { useCallback, useMemo, useState } from 'react';
import type { DataTableRowGrouping } from '../DataTable.types';

export interface UseGroupingModelParams<T> {
  rowGrouping?: DataTableRowGrouping<T>;
}

export interface GroupingModel {
  collapsedGroups: ReadonlySet<string>;
  isGroupCollapsed: (groupType: string) => boolean;
  toggleGroup: (groupType: string) => void;
  collapseAllGroups: () => void;
  expandAllGroups: () => void;
}

export function useGroupingModel<T>({
  rowGrouping,
}: UseGroupingModelParams<T>): GroupingModel {
  const [collapsedGroups, setCollapsedGroups] = useState<ReadonlySet<string>>(() => new Set());

  const isGroupCollapsed = useCallback(
    (groupType: string): boolean => {
      return collapsedGroups.has(groupType);
    },
    [collapsedGroups]
  );

  const toggleGroup = useCallback((groupType: string) => {
    setCollapsedGroups((current) => {
      const next = new Set(current);
      if (next.has(groupType)) {
        next.delete(groupType);
      } else {
        next.add(groupType);
      }
      return next;
    });
  }, []);

  const collapseAllGroups = useCallback(() => {
    if (!rowGrouping) return;
    const all = new Set<string>(rowGrouping.groups.map((g) => String(g.type)));
    setCollapsedGroups(all);
  }, [rowGrouping]);

  const expandAllGroups = useCallback(() => {
    setCollapsedGroups(new Set());
  }, []);

  return useMemo(
    () => ({
      collapsedGroups,
      isGroupCollapsed,
      toggleGroup,
      collapseAllGroups,
      expandAllGroups,
    }),
    [collapsedGroups, isGroupCollapsed, toggleGroup, collapseAllGroups, expandAllGroups]
  );
}
