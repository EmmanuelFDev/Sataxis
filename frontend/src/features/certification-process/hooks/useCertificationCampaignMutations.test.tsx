// @vitest-environment jsdom
import type { PropsWithChildren } from 'react';
import { act, renderHook, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider, useQuery } from '@tanstack/react-query';
import { expect, it, vi } from 'vitest';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { CertificationCampaignPayload } from '../certificationProcessModel';
import { certificationProcessApi } from '../services/certificationProcessApi';
import { useCertificationCampaignMutations } from './useCertificationCampaignMutations';

vi.mock('@/shared/hooks/useToastNotification', () => ({ notifySuccess: vi.fn(), notifyError: vi.fn() }));

const id = '10000000-0000-0000-0000-000000000001';
const original: CertificationCampaignPayload = {
  requestId: '20000000-0000-0000-0000-000000000001',
  campaignName: 'Campaña de prueba',
  ownerPersonId: '30000000-0000-0000-0000-000000000001',
  scopeDefinition: {
    orientation: 'OrganizationalToTechnical',
    organizationalSelection: { all: true, dimensions: [] },
    technicalSelection: { all: true, dimensions: [] },
  },
  executionMode: 'RunNow', remediationMode: 'None', rowVersion: 'versión-original',
};

it.each([false, true])('evita releer la ficha activa al transferirla (transferencia=%s)', async transfer => {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const wrapper = ({ children }: PropsWithChildren) => <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  const read = vi.fn().mockResolvedValue(original);
  const key = DOMAIN_QUERIES.certificationCampaigns.keys.draft(id, 'edit');
  const save = vi.spyOn(certificationProcessApi, 'saveDraft').mockResolvedValue({
    campaign: { id, rowVersion: 'versión-nueva' }, message: 'Borrador guardado.',
  });
  const { result, unmount } = renderHook(() => {
    useQuery({ queryKey: key, queryFn: read });
    return useCertificationCampaignMutations();
  }, { wrapper });
  try {
    await waitFor(() => expect(read).toHaveBeenCalledTimes(1));
    const payload = transfer ? { ...original, ownerPersonId: '30000000-0000-0000-0000-000000000002' }
      : { ...original, description: 'Otro texto' };
    await act(async () => { await result.current.saveDraftMutation.mutateAsync({ campaignId: id, original, payload }); });
    expect(read).toHaveBeenCalledTimes(transfer ? 1 : 2);
    expect(client.getQueryState(key)?.isInvalidated).toBe(transfer);
  } finally {
    unmount();
    client.clear();
    save.mockRestore();
  }
});
