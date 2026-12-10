import { useCallback } from 'react';
import { useLocation } from 'react-router-dom';
import { z } from 'zod';
import { useEntityNavigation } from '@/shared/hooks/useEntityNavigation';
const schema = z.object({ orgTreeRoleType: z.enum(['technical', 'permissions']).optional() });
export type OrgTreeRoleType = 'technical' | 'permissions';
export function useOrgTreeRoleTypeNavigation() {
  const location = useLocation();
  const navigation = useEntityNavigation();
  const parsed = schema.safeParse(location.state ?? {});
  const selectedRoleType = parsed.success ? parsed.data.orgTreeRoleType ?? 'technical' : 'technical';
  const selectRoleType = useCallback((type: string) => {
    if (!['technical', 'permissions'].includes(type) || type === selectedRoleType) return;
    navigation({ strategy: 'state', selection: [['orgTreeRoleType', type],
      ['orgTreeEntityId', null], ['orgTreeEntityKind', null], ['orgTreeEntityNodeKey', null],
      ['orgTreeEntityMode', null], ['orgTreeEntityRowKey', null], ['orgTreeEntitySource', null]] }, { replace: true });
  }, [navigation, selectedRoleType]);
  return { selectedRoleType, selectRoleType };
}
