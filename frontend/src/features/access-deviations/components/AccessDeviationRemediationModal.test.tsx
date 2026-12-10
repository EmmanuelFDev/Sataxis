// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { accessRemediationTasksApi } from '@/features/access-change-tasks/api/accessRemediationTasksApi';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { mapAccessDeviation } from '../domain/accessDeviationMapper';
import { AccessDeviationRemediationModal } from './AccessDeviationRemediationModal';

afterEach(() => { cleanup(); vi.restoreAllMocks(); });

it.each([
  { deviationType: 'MissingRequiredAccess', label: 'Asignar', operation: 'GrantTechnicalPermission' },
  { deviationType: 'UnauthorizedAccess', label: 'Revocar', operation: 'RevokeTechnicalPermission' },
])('anticipa el Motivo de la política efectiva al $label', async ({ deviationType, label, operation }) => {
  const preview = vi.spyOn(accessRemediationTasksApi, 'previewCreationReason')
    .mockResolvedValue({ mode: 'Required', requiredByApproval: true });
  const create = vi.spyOn(accessRemediationTasksApi, 'create')
    .mockResolvedValue({ id: null, governedTask: null, message: 'Solicitud registrada.' });
  const client = new QueryClient();
  const origin = mapAccessDeviation({ id: 'hallazgo', status: 'Open', deviationType, technicalPermissionId: 'permiso' });
  render(<MemoryRouter><QueryClientProvider client={client}><SataxisDialogHost />
    <AccessDeviationRemediationModal deviation={origin} onClose={() => {}} onCreated={() => {}} />
  </QueryClientProvider></MemoryRouter>);
  fireEvent.click(screen.getByRole('button', { name: label }));
  const dialog = await screen.findByRole('dialog', { name: 'Confirmar cambios' });
  const confirm = within(dialog).getByRole('button', { name: label });
  fireEvent.click(confirm);
  expect(preview).toHaveBeenCalledWith(expect.objectContaining({ accessDeviationId: 'hallazgo', remediationType: operation }));
  expect(create).not.toHaveBeenCalled();
  fireEvent.change(within(dialog).getByRole('textbox'), { target: { value: 'Cambio confirmado por el área' } });
  fireEvent.click(confirm);
  await waitFor(() => expect(create).toHaveBeenCalledWith(expect.objectContaining({
    accessDeviationId: 'hallazgo', remediationType: operation, justification: 'Cambio confirmado por el área',
  })));
});
