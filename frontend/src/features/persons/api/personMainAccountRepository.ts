import { api } from '@/services/api';
import type { MainAccountSource, ChangeMainAccountRequest } from '../accounts/domain/mainAccountTypes';

export async function getPersonMainAccount(personId: string, signal?: AbortSignal): Promise<MainAccountSource> {
  const source = await api.raw<Omit<MainAccountSource, 'accountId'> & { accountId?: string | null }>(
    `/api/persons/${personId}/applicationconnectoraccountrecipients/mainaccount`, { signal: signal });
  // La proyección pública omite IDs nulos; el contrato de edición exige ausencia explícita.
  return { ...source, accountId: source.accountId ?? null };
}

export function changePersonMainAccount(personId: string, request: ChangeMainAccountRequest) {
  return api.raw<{ workerDispatch?: { status: string; blockReason?: string }; snapshot?: { status: string } }>(
    `/api/persons/${personId}/applicationconnectoraccountrecipients/mainaccount`, {
      method: 'PUT', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(request),
    });
}
