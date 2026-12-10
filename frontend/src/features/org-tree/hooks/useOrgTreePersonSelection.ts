import { useCallback, useEffect } from 'react';
import { useLocation } from 'react-router-dom';
import type { EntityId } from '@/shared/entityId';
import { useEntityNavigation } from '@/shared/hooks/useEntityNavigation';
import { orgTreePersonNavigationSchema } from '../domain/orgTreePersonNavigation';

export function useOrgTreePersonSelection(nodeKey: string) {
  const location = useLocation();
  const navigateEntity = useEntityNavigation();
  const parsed = orgTreePersonNavigationSchema.safeParse(location.state ?? {});
  const state = parsed.success ? parsed.data : undefined;
  const belongsToNode = state?.orgTreePersonNodeKey === nodeKey;
  const id = belongsToNode ? state?.orgTreePersonId ?? null : null;
  const mode = id ? state?.orgTreePersonMode ?? 'view' : null;

  const selectPerson = useCallback((personId: EntityId, nextMode: 'view' | 'edit', replace = false) => {
    navigateEntity({
      strategy: 'state',
      selection: [
        ['orgTreePersonId', personId],
        ['orgTreePersonMode', nextMode],
        ['orgTreePersonNodeKey', nodeKey],
      ],
      detailHistory: { scope: `orgtree:person:${nodeKey}`, open: true, currentOpen: Boolean(id) },
    }, { replace });
  }, [id, navigateEntity, nodeKey]);

  const clearSelection = useCallback((replace = false) => {
    navigateEntity({
      strategy: 'state',
      selection: [
        ['orgTreePersonId', null], ['orgTreePersonMode', null], ['orgTreePersonNodeKey', null],
      ],
      detailHistory: {
        scope: `orgtree:person:${nodeKey}`, open: false, currentOpen: Boolean(id),
        closeBehavior: replace ? 'replace' : 'back',
      },
    });
  }, [id, navigateEntity, nodeKey]);

  useEffect(() => {
    if (state?.orgTreePersonId && !belongsToNode) clearSelection(true);
  }, [belongsToNode, clearSelection, state?.orgTreePersonId]);

  return { id, mode, selectPerson, clearSelection };
}
