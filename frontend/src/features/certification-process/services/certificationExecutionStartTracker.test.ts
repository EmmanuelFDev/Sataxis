import { expect, it, vi } from 'vitest';
import type { EntityId } from '@/shared/entityId';
import type { CampaignRunRow } from '../domain/certificationExecution.types';
import { waitForCertificationRun } from './certificationExecutionStartTracker';

const campaignId = '11111111-1111-4111-8111-111111111111' as EntityId;
const runId = '22222222-2222-4222-8222-222222222222' as EntityId;

function campaignRun(): CampaignRunRow {
  return {
    id: runId,
    campaignId,
    campaignName: 'Certificación inmediata',
    code: 'CRT-1',
    runNumber: 'RUN-1',
    executionQueueItemId: null,
    status: 'Running',
    startedAt: '2026-11-11T12:00:00Z',
    finishedAt: null,
    totalItems: 0,
    accessCount: 0,
    incidentCount: 0,
    compliantAccessCount: 0,
    compliantCount: 0,
    missingCount: 0,
    excessCount: 0,
    orphanCount: 0,
    forbiddenCount: 0,
    remediationCount: 0,
    evaluationVersion: '',
    message: '',
    evaluatedCount: 0,
    notEvaluableCount: 0,
    evidenceStatus: '',
    availableEvidenceSourceCount: 0,
    unavailableEvidenceSourceCount: 0,
    retryOfRunId: null,
    deviationCount: 0,
    systemTimeZoneId: 'America/Argentina/Buenos_Aires',
    verifiedAt: null,
    verificationComment: '',
    canVerify: false,
    rowVersion: '',
  };
}

it('espera la publicación del run aunque la alta gobernada todavía no tenga queueItemId', async () => {
  const loadRun = vi.fn().mockResolvedValue(campaignRun());

  const result = await waitForCertificationRun(campaignId, new Date('2026-11-11T11:59:55Z'), {
    timeoutMs: 1_000,
    runRetryDelaysMs: [0],
    loadRun,
  });

  expect(result).toMatchObject({ status: 'ready', runId });
  expect(loadRun).toHaveBeenCalledWith(campaignId, new Date('2026-11-11T11:59:55Z'), undefined);
});
