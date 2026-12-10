import { expect, it } from 'vitest';
import type { CampaignRow } from '../certificationProcessModel';
import { hasStartedLiveCertificationExecution, resolveCampaignDisplayStatus } from './campaignDisplayStatus';

const completedCampaign: Pick<CampaignRow, 'status' | 'activeRunId' | 'activeRunProgress'> = {
  status: 'Completed',
  activeRunId: null,
  activeRunProgress: null,
};

const activeProgress = {
  queueItemId: '11111111-1111-4111-8111-111111111111',
  status: 'Running',
  isTerminal: false,
  progressPercent: 25,
  progressCurrent: 1,
  progressTotal: 4,
  progressMessage: 'Leyendo fuentes',
  errorMessage: '',
  lastProgressAt: null,
};

it('agrupa una ejecución adicional por el estado visible sin cambiar el estado guardado de la campaña', () => {
  expect(resolveCampaignDisplayStatus(completedCampaign)).toBe('Completed');
  expect(resolveCampaignDisplayStatus(completedCampaign, true)).toBe('PendingExecution');
  expect(resolveCampaignDisplayStatus({ ...completedCampaign, activeRunProgress: activeProgress }))
    .toBe('PendingExecution');

  const runningCampaign = {
    ...completedCampaign,
    activeRunId: '22222222-2222-4222-8222-222222222222',
    activeRunProgress: activeProgress,
  };
  expect(resolveCampaignDisplayStatus(runningCampaign)).toBe('Running');
  expect(hasStartedLiveCertificationExecution(runningCampaign)).toBe(true);
  expect(resolveCampaignDisplayStatus({
    ...runningCampaign,
    activeRunProgress: { ...activeProgress, status: 'Paused' },
  })).toBe('Paused');
  expect(resolveCampaignDisplayStatus({
    ...completedCampaign,
    activeRunProgress: { ...activeProgress, status: 'Completed', isTerminal: true },
  })).toBe('Completed');
  expect(completedCampaign.status).toBe('Completed');
});
