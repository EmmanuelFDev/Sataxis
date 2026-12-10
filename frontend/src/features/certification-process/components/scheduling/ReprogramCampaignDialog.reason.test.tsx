// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { MemoryRouter } from 'react-router-dom';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import type { EntityId } from '@/shared/entityId';
import type { CampaignRow } from '../../certificationProcessModel';
import { ReprogramCampaignDialog } from './ReprogramCampaignDialog';
import { ReprogramRecurrenceDialog } from './CampaignRecurrenceActions';

vi.mock('@/services/systemTimeZone', async original => ({
  ...await original<typeof import('@/services/systemTimeZone')>(),
  useSystemTimeZone: () => ({ data: { ianaId: 'UTC' }, isLoading: false }),
  systemTimeZoneLabel: () => 'UTC',
}));
vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', async original => ({
  ...await original<typeof import('@/features/access-approval-policy/hooks/useActionExecutionPolicy')>(),
  useActionExecutionPolicy: () => ({ isReady: true, operationReasonMode: 'Optional', operationReasonRequiredByApproval: false }),
}));

const campaign: CampaignRow = {
  id: '11111111-1111-4111-8111-111111111111' as EntityId,
  name: 'Campaña de prueba', code: 'CMP-1', rowVersion: 'AAAAAAABAAA=', status: 'Scheduled',
  executionMode: 'Recurring', startDate: '2026-11-12T12:00:00Z', endDate: null, companyId: null,
  ownerPersonId: null, versionNumber: 1, recurrenceFrequency: 'Daily', recurrenceWeekDay: '',
  recurrenceDayMode: '', recurrenceDayOfMonth: null, recurrenceWeekOrdinal: '',
  recurrenceMonthInterval: 1, recurrenceMonth: null, recurrenceStartLocal: '2026-11-12T12:00:00',
  recurrenceEndLocalDate: null, recurrenceMaxOccurrences: 5, recurrenceRevision: 1,
  recurrenceGeneratedOccurrences: 0, recurrenceStatus: 'Active', nextOccurrenceAt: null,
  cronExpression: '', scheduleDescription: null, canEdit: true, editBlockReason: null,
  deletionPending: false, deletionTaskId: null, canDelete: true, deleteBlockReason: null,
};

beforeEach(() => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  vi.stubGlobal('matchMedia', (query: string) => ({ matches: false, media: query, onchange: null,
    addListener() {}, removeListener() {}, addEventListener() {}, removeEventListener() {}, dispatchEvent() { return true; } }));
});
afterEach(() => { cleanup(); vi.unstubAllGlobals(); });

it.each([false, true])('conserva el Motivo de reprogramación al volver y protege el cierre: recurrencia=%s', async recurrence => {
  const onClose = vi.fn();
  render(<MemoryRouter>{recurrence
    ? <ReprogramRecurrenceDialog open campaign={campaign} onClose={onClose} onConfirm={vi.fn()} />
    : <ReprogramCampaignDialog open campaign={campaign} onClose={onClose} onConfirm={vi.fn()} />}
    <SataxisDialogHost />
  </MemoryRouter>);
  const title = recurrence ? 'Reprogramar recurrencia' : 'Reprogramar campaña';
  const main = await screen.findByRole('dialog', { name: title });
  const action = recurrence ? 'Reprogramar recurrencia' : 'Reprogramar';
  await waitFor(() => expect(within(main).getByRole('button', { name: action }).hasAttribute('disabled')).toBe(false));
  fireEvent.click(within(main).getByRole('button', { name: action }));
  let prompt = await screen.findByRole('dialog', { name: 'Confirmar reprogramación' });
  fireEvent.change(within(prompt).getByRole('textbox'), { target: { value: 'Motivo pendiente de guardar' } });
  fireEvent.click(within(prompt).getByRole('button', { name: 'Volver' }));

  fireEvent.click(within(main).getByRole('button', { name: 'Cancelar' }));
  const discard = await screen.findByRole('dialog', { name: 'Cambios sin guardar' });
  expect(onClose).not.toHaveBeenCalled();
  fireEvent.click(within(discard).getByRole('button', { name: 'Seguir editando' }));
  expect(onClose).not.toHaveBeenCalled();

  fireEvent.click(within(main).getByRole('button', { name: action }));
  prompt = await screen.findByRole('dialog', { name: 'Confirmar reprogramación' });
  expect((within(prompt).getByRole('textbox') as HTMLTextAreaElement).value).toBe('Motivo pendiente de guardar');
});
