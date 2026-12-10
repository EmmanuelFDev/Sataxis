import { useCallback, useEffect } from 'react';
import { useLocation } from 'react-router-dom';
import { z } from 'zod';
import type { EntityId } from '@/shared/entityId';
import { useEntityNavigation } from '@/shared/hooks/useEntityNavigation';
import { orgTreeDetailTabSchema } from '../api/orgTreeDetailSchemas';

const selectionSchema = z.object({
  orgTreeNodeId: z.string().optional(),
  orgTreeDetailTab: orgTreeDetailTabSchema.optional(),
  orgTreeIncludeDescendants: z.boolean().optional(),
  orgTreeRoleType: z.enum(['technical', 'permissions']).optional().catch('technical'),
  orgTreeEntityId: z.string().nullish(),
  orgTreeEntityKind: z.enum(['account', 'position', 'laborRole', 'technicalRole', 'technicalPermission', 'agileAssignment']).nullish(),
  orgTreeEntityMode: z.enum(['view', 'edit']).nullish(),
  orgTreeEntityNodeKey: z.string().nullish(),
  orgTreeEntityRowKey: z.string().nullish(),
  orgTreeEntitySource: z.string().nullish(),
});
export type OrgTreeEntityKind = NonNullable<z.infer<typeof selectionSchema>['orgTreeEntityKind']>;

export function useOrgTreeEntitySelection(nodeKey: string, kind: OrgTreeEntityKind) {
  const location = useLocation();
  const navigateEntity = useEntityNavigation();
  const parsed = selectionSchema.safeParse(location.state ?? {});
  const state = parsed.success ? parsed.data : undefined;
  const belongsToContext = state?.orgTreeEntityNodeKey === nodeKey && state.orgTreeEntityKind === kind;
  const id = belongsToContext ? state?.orgTreeEntityId ?? null : null;
  const mode = id ? state?.orgTreeEntityMode ?? 'view' : null;
  const selectEntity = useCallback((entityId: EntityId, nextMode: 'view' | 'edit' = 'view', replace = false,
    rowKey?: string, source?: string) => {
    navigateEntity({
      strategy: 'state',
      selection: [
        ['orgTreeEntityId', entityId], ['orgTreeEntityKind', kind],
        ['orgTreeEntityMode', nextMode], ['orgTreeEntityNodeKey', nodeKey],
        ['orgTreeEntityRowKey', rowKey ?? String(entityId)], ['orgTreeEntitySource', source ?? null],
      ],
      detailHistory: { scope: `orgtree:${kind}:${nodeKey}`, open: true, currentOpen: Boolean(id) },
    }, { replace });
  }, [id, kind, navigateEntity, nodeKey]);
  const clearSelection = useCallback((replace = false) => {
    navigateEntity({
      strategy: 'state',
      selection: [
        ['orgTreeEntityId', null], ['orgTreeEntityKind', null],
        ['orgTreeEntityMode', null], ['orgTreeEntityNodeKey', null],
        ['orgTreeEntityRowKey', null], ['orgTreeEntitySource', null],
      ],
      detailHistory: {
        scope: `orgtree:${kind}:${nodeKey}`, open: false, currentOpen: Boolean(id),
        closeBehavior: replace ? 'replace' : 'back',
      },
    });
  }, [id, kind, navigateEntity, nodeKey]);
  useEffect(() => {
    if (state?.orgTreeEntityId && !belongsToContext) clearSelection(true);
  }, [belongsToContext, clearSelection, state?.orgTreeEntityId]);
  return { id, mode, rowKey: belongsToContext ? state?.orgTreeEntityRowKey : null,
    source: belongsToContext ? state?.orgTreeEntitySource : null, selectEntity, clearSelection };
}

export function orgTreeCatalogContextChanges(currentState: unknown, nextState: unknown) {
  const current = selectionSchema.safeParse(currentState ?? {});
  const next = selectionSchema.safeParse(nextState ?? {});
  if (!current.success || !next.success) return true;
  return current.data.orgTreeNodeId !== next.data.orgTreeNodeId
    || (current.data.orgTreeIncludeDescendants ?? true) !== (next.data.orgTreeIncludeDescendants ?? true)
    || (current.data.orgTreeDetailTab ?? 'persons') !== (next.data.orgTreeDetailTab ?? 'persons')
    || (current.data.orgTreeRoleType ?? 'technical') !== (next.data.orgTreeRoleType ?? 'technical')
    || current.data.orgTreeEntityId !== next.data.orgTreeEntityId
    || current.data.orgTreeEntityRowKey !== next.data.orgTreeEntityRowKey;
}
