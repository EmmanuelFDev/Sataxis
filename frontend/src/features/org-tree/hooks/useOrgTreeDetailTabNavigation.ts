import { useCallback, useMemo } from 'react';
import { useLocation, useNavigate } from 'react-router-dom';
import type { OrgTreeDetailTab } from '../api/orgTreeDetailContracts';
import { createEntityNavigationState } from '@/shared/hooks/entityNavigation';

const ORG_TREE_DETAIL_TAB_STATE_KEY = 'orgTreeDetailTab';
const ORG_TREE_DESCENDANTS_STATE_KEY = 'orgTreeIncludeDescendants';
const ORG_TREE_DETAIL_TABS: readonly OrgTreeDetailTab[] = [
  'persons',
  'accounts',
  'positions',
  'laborRoles',
  'roles',
  'tribes',
];

function stateRecord(state: unknown): Record<string, unknown> {
  return state && typeof state === 'object' && !Array.isArray(state)
    ? state as Record<string, unknown>
    : {};
}

function isOrgTreeDetailTab(value: unknown): value is OrgTreeDetailTab {
  return typeof value === 'string'
    && ORG_TREE_DETAIL_TABS.includes(value as OrgTreeDetailTab);
}

export function useOrgTreeDetailTabNavigation() {
  const location = useLocation();
  const navigate = useNavigate();
  const activeTab = useMemo(() => {
    const candidate = stateRecord(location.state)[ORG_TREE_DETAIL_TAB_STATE_KEY];
    return isOrgTreeDetailTab(candidate) ? candidate : 'persons';
  }, [location.state]);
  const includeDescendants = stateRecord(location.state)[ORG_TREE_DESCENDANTS_STATE_KEY] !== false;

  const selectTab = useCallback((tab: OrgTreeDetailTab) => {
    if (tab === activeTab) return;
    navigate(
      { pathname: location.pathname, search: location.search, hash: location.hash },
      {
        replace: true,
        state: {
          ...createEntityNavigationState(location.state, {
            strategy: 'state',
            selection: [['orgTreePersonId', null], ['orgTreePersonMode', null], ['orgTreePersonNodeKey', null],
              ['orgTreeEntityId', null], ['orgTreeEntityKind', null], ['orgTreeEntityMode', null],
              ['orgTreeEntityNodeKey', null], ['orgTreeEntityRowKey', null], ['orgTreeEntitySource', null]],
          }),
          [ORG_TREE_DETAIL_TAB_STATE_KEY]: tab,
        },
      },
    );
  }, [activeTab, location.hash, location.pathname, location.search, location.state, navigate]);

  const selectDescendants = useCallback((include: boolean) => {
    if (include === includeDescendants) return;
    navigate(
      { pathname: location.pathname, search: location.search, hash: location.hash },
      {
        replace: true,
        state: {
          ...createEntityNavigationState(location.state, {
            strategy: 'state',
            selection: [['orgTreePersonId', null], ['orgTreePersonMode', null], ['orgTreePersonNodeKey', null],
              ['orgTreeEntityId', null], ['orgTreeEntityKind', null], ['orgTreeEntityMode', null],
              ['orgTreeEntityNodeKey', null], ['orgTreeEntityRowKey', null], ['orgTreeEntitySource', null]],
          }),
          [ORG_TREE_DESCENDANTS_STATE_KEY]: include,
        },
      },
    );
  }, [includeDescendants, location.hash, location.pathname, location.search, location.state, navigate]);

  return { activeTab, selectTab, includeDescendants, selectDescendants };
}
