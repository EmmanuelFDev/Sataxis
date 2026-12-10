// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { RecipientRetentionReviewResult } from './RecipientRetentionReviewResult';

afterEach(() => { cleanup(); vi.restoreAllMocks(); });

it('espera el resultado del conjunto aunque la enumeración esté Completed y refresca sin polling', async () => {
  const id = '11111111-1111-4111-8111-111111111111';
  const entry = { entryId: '22222222-2222-4222-8222-222222222222',
    accountId: '33333333-3333-4333-8333-333333333333', accountName: 'Cuenta de revisión',
    applicationId: '44444444-4444-4444-8444-444444444444', applicationName: 'Aplicación de prueba',
    connectorId: '55555555-5555-4555-8555-555555555555', connectorName: 'Conector de prueba',
    outcome: 'PendingVerification', reason: 'Falta verificar el destino registrado.' };
  let result = { items: [entry], total: 1, page: 1, pageSize: 20, reviewed: 1, retired: 0,
    retained: 0, pendingVerification: 1, failed: 0, omitted: 0, isFinal: false };
  const read = vi.spyOn(api, 'raw').mockImplementation(async () => result);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  const view = (version: string) => <MemoryRouter><QueryClientProvider client={client}>
    <RecipientRetentionReviewResult item={{ id, status: 'Completed', resultJson: version }} />
  </QueryClientProvider></MemoryRouter>;
  const rendered = render(view('enumerado'));
  await screen.findByText(/Revisión en curso o pendiente de consultas/);
  expect(screen.queryByText(/Revisión terminada/)).toBeNull();
  await screen.findByText('Cuenta de revisión');
  await screen.findByText('Pendiente de consulta');
  result = { ...result, retired: 1, pendingVerification: 0, isFinal: true,
    items: [{ ...entry, outcome: 'Retired', reason: 'Se retiró el vínculo y se conservó la Cuenta.' }] };
  rendered.rerender(view('consultas-finalizadas'));
  await screen.findByText(/Revisión terminada/);
  await screen.findByText('Retirado');
  await screen.findByText('Se retiró el vínculo y se conservó la Cuenta.');
  expect(read).toHaveBeenCalledWith(`/api/executionqueue/${id}/recipientretentionreview?page=1&pageSize=20`, { signal: expect.any(AbortSignal) });
  rendered.unmount(); client.clear();
});
