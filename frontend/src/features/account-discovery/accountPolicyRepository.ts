import { api } from '@/services/api';
import type { AccountNamePolicy, AccountPolicyPreview, AccountPolicyView } from './accountPolicyTypes';

export const getAccountPolicy = (connectorId?: string, signal?: AbortSignal) => api.raw<AccountPolicyView>(
  `/api/accountpolicies${connectorId ? `?connectorId=${encodeURIComponent(connectorId)}` : ''}`, { signal: signal });

export const previewAccountPolicy = (personId: string, policy: AccountNamePolicy, accountNames: string[]) =>
  api.post<AccountPolicyPreview>('/api/accountpolicies/preview', { personId, ...policy, accountNames }, { query: true });
