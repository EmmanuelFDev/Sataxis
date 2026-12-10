// @vitest-environment jsdom
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import {
  emptyAccessGovernancePolicyDraft,
} from '../domain/accessGovernancePolicyModel';
import type { AccessGovernancePolicyCatalogs } from '../hooks/useAccessGovernancePolicyCatalogs';
import { AccessGovernancePolicyForm } from './AccessGovernancePolicyForm';

afterEach(() => {
  cleanup();
  vi.restoreAllMocks();
});

const emptyCatalogs: AccessGovernancePolicyCatalogs = {
  platforms: [],
  applications: [],
  connectors: [],
  platformMap: new Map(),
  applicationMap: new Map(),
  connectorMap: new Map(),
  availableApplications: [],
  availableConnectors: [],
  scopes: [],
  connectorTypes: [],
  technicalActions: [],
  isLoading: false,
};

describe('AccessGovernancePolicyForm', () => {
  it('vuelve a consultar los selectores por plataforma sola y por cada combinación de contexto', async () => {
    const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
    const raw = vi.spyOn(api, 'raw').mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 20 });
    const platform = '11111111-1111-4111-8111-111111111111';
    const application = '22222222-2222-4222-8222-222222222222';
    const connector = '33333333-3333-4333-8333-333333333333';
    const contextFields = ['technicalPlatformId', 'businessApplicationId', 'connectorType',
      'connectorId', 'minimumCriticality', 'technicalAction'] as const;
    const form = (context: Partial<typeof emptyAccessGovernancePolicyDraft>) => (
      <QueryClientProvider client={client}>
        <AccessGovernancePolicyForm draft={{ ...emptyAccessGovernancePolicyDraft, ...context }}
          setDraft={vi.fn()} fieldErrors={{}} catalogs={emptyCatalogs} isCreate />
      </QueryClientProvider>
    );
    const view = render(form({ technicalPlatformId: platform }));
    expect(screen.getByText('Activa')).toBeTruthy();
    expect(screen.queryByText('Criticidad mínima')).toBeNull();
    fireEvent.click(screen.getByRole('tab', { name: 'Alcance' }));
    expect(screen.getByRole('tab', { name: 'Filtros generales', selected: true })).toBeTruthy();
    expect(screen.getByText('Criticidad mínima')).toBeTruthy();
    const grant = screen.getByRole('switch', { name: 'Otorgamiento de acceso' });
    const revoke = screen.getByRole('switch', { name: 'Revocación de acceso' });
    fireEvent.click(screen.getByRole('tab', { name: 'Acceso específico' }));
    expect(screen.getByRole('switch', { name: 'Otorgamiento de acceso' })).toBe(grant);
    expect(screen.getByRole('switch', { name: 'Revocación de acceso' })).toBe(revoke);

    for (const context of [
      { technicalPlatformId: platform },
      { businessApplicationId: application },
      { connectorType: 'ActiveDirectory' },
      { connectorId: connector },
      { technicalPlatformId: platform, businessApplicationId: application, connectorType: 'ActiveDirectory',
        connectorId: connector, minimumCriticality: 'High' as const, technicalAction: 'AdGroupMembership' },
      {},
    ]) {
      view.rerender(form(context));
      await waitFor(() => {
        for (const kind of ['technicalroles', 'technicalpermissions']) {
          const request = raw.mock.calls.map(([path]) => new URL(String(path), 'https://sataxis.test'))
            .find(url => url.pathname.endsWith(`/technicalaccesscatalog/${kind}`)
              && contextFields.every(field => url.searchParams.get(field) === (field === 'technicalAction' && kind === 'technicalroles'
                ? null : (context as Partial<typeof emptyAccessGovernancePolicyDraft>)[field] ?? null)));
          expect(request).toBeDefined();
          expect(request?.searchParams.get('matchDeclaredRoleScope')).toBe(kind === 'technicalroles' ? 'true' : null);
        }
      });
    }
    client.clear();
  });

  it('abre Alcance y su subpestaña cuando hay un error en el acceso específico', async () => {
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    vi.spyOn(api, 'raw').mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 20 });
    render(
      <QueryClientProvider client={client}>
        <AccessGovernancePolicyForm
          draft={emptyAccessGovernancePolicyDraft}
          setDraft={vi.fn()}
          fieldErrors={{ technicalPermissionId: 'Verificá el permiso técnico seleccionado.' }}
          catalogs={emptyCatalogs}
          isCreate
        />
      </QueryClientProvider>,
    );

    expect(await screen.findByText('Verificá el permiso técnico seleccionado.')).toBeTruthy();
    expect(screen.getByRole('tab', { name: 'Alcance', selected: true })).toBeTruthy();
    expect(screen.getByRole('tab', { name: 'Acceso específico', selected: true })).toBeTruthy();
  });

  it('marca la tarjeta del nivel vacío y mantiene visible el mensaje de error', async () => {
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    render(
      <QueryClientProvider client={client}>
        <AccessGovernancePolicyForm
          draft={{
            ...emptyAccessGovernancePolicyDraft,
            requiredApprovalCount: 1,
            approvalLevels: [{ userId: null, groupId: null, label: '' }],
          }}
          setDraft={vi.fn()}
          fieldErrors={{ approvalLevels: 'Seleccioná un aprobador en cada nivel.' }}
          catalogs={emptyCatalogs}
          isCreate
        />
      </QueryClientProvider>,
    );

    await waitFor(() => expect(document.querySelectorAll('[aria-invalid="true"]')).toHaveLength(1));
    expect(document.querySelector('[aria-invalid="true"]')?.className).toContain('border-red-500');
    expect(screen.getByText('Seleccionar aprobador')).toBeTruthy();
    expect(screen.getByText('Seleccioná un aprobador en cada nivel.')).toBeTruthy();
  });
});
