import { beforeEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { certificationProcessApi } from './certificationProcessApi';

vi.mock('@/services/api', () => ({ api: { raw: vi.fn() } }));

const id = '170160e0-3996-487e-a04d-c8c761f05ee4';
const settings = { rowVersion: 'AAAAAAAAAAA=', reason: 'Revisión anual', startAt: '2031-06-03T12:00:00Z' };

beforeEach(() => {
  vi.mocked(api.raw).mockReset().mockResolvedValue({});
});

it('ejecuta un borrador con el Motivo y la versión leída, sin programarlo', async () => {
  await certificationProcessApi.activateDraftCampaign(id, settings, 'RunNow');
  expect(api.raw).toHaveBeenCalledExactlyOnceWith(`/api/certificationworkbench/campaigns/${id}/run`, {
    method: 'POST', signal: undefined,
    body: JSON.stringify({ rowVersion: settings.rowVersion, reason: settings.reason }),
  });
});

it('conserva la fecha seleccionada para Programar', async () => {
  await certificationProcessApi.activateDraftCampaign(id, settings, 'ScheduleOnce');
  expect(api.raw).toHaveBeenCalledExactlyOnceWith(`/api/certificationworkbench/campaigns/${id}/schedule`,
    expect.objectContaining({ method: 'POST', body: expect.stringContaining(settings.startAt) }));
});

it('devuelve la ficha pendiente de una copia sin confundirla con una campaña aplicada', async () => {
  const governedTask = { executor: 'Api', applicationStatus: 'PendingApproval', id: 'ficha' };
  vi.mocked(api.raw).mockResolvedValue({ campaign: { id }, governedTask, message: 'Requiere aprobación' });
  const result = await certificationProcessApi.cloneCampaign(id, {
    requestId: crypto.randomUUID(), campaignName: 'Ventas', executionMode: 'RunNow', remediationMode: 'None',
    rowVersion: settings.rowVersion, scopeDefinition: {
      orientation: 'OrganizationalToTechnical',
      organizationalSelection: { all: true, dimensions: [] },
      technicalSelection: { all: true, dimensions: [] },
    },
  }, undefined, 'Clonar borrador');
  expect(result.governedTask).toEqual(governedTask);
  expect(api.raw).toHaveBeenCalledTimes(1);
});
