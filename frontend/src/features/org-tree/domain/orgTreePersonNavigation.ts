import { z } from 'zod';
import { orgTreeDetailTabSchema } from '../api/orgTreeDetailSchemas';

export const orgTreePersonNavigationSchema = z.object({
  orgTreeNodeId: z.string().optional(),
  orgTreeDetailTab: orgTreeDetailTabSchema.optional(),
  orgTreeIncludeDescendants: z.boolean().optional(),
  orgTreePersonId: z.string().min(1).optional(),
  orgTreePersonMode: z.enum(['view', 'edit']).optional(),
  orgTreePersonNodeKey: z.string().min(1).optional(),
});

/** Cambiar la unidad o la pestaña desmonta la ficha y debe consultar su borrador. */
export function orgTreePersonContextChanges(currentState: unknown, nextState: unknown) {
  const current = orgTreePersonNavigationSchema.safeParse(currentState ?? {});
  const next = orgTreePersonNavigationSchema.safeParse(nextState ?? {});
  if (!current.success || !next.success) return true;
  return current.data.orgTreeNodeId !== next.data.orgTreeNodeId
    || (current.data.orgTreeIncludeDescendants ?? true) !== (next.data.orgTreeIncludeDescendants ?? true)
    || (current.data.orgTreeDetailTab ?? 'persons') !== (next.data.orgTreeDetailTab ?? 'persons');
}
