import { api } from '@/services/api';
import type { OrgTreeNodeDto } from './orgTreeContracts';
import { orgTreeResponseSchema } from './orgTreeSchemas';

export const orgTreeRepository = {
  async fetchTree(signal?: AbortSignal): Promise<OrgTreeNodeDto[]> {
    const raw = await api.raw<unknown>('/api/organizationtree/tree', { signal: signal });
    const parsed = orgTreeResponseSchema.parse(raw);
    return parsed.tree;
  },

};
