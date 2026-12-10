// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, RouterProvider } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import { useAccessChangeTaskActions } from '../../hooks/useAccessChangeTaskActions';
import { PendingAccessScheduleDialog } from './PendingAccessScheduleDialog';

vi.mock('@/shared/governed-operations/useGeneralOperationReasonMode', () => ({ useGeneralOperationReasonMode: () => 'Optional' }));
vi.mock('@/services/systemTimeZone', () => ({ useSystemTimeZone: () => ({ data: { ianaId: 'UTC' } }),
  systemLocalDateTimeToUtc: (value: string) => value }));
afterEach(cleanup);

function Harness() {
  const actions = useAccessChangeTaskActions();
  return <><button onClick={() => actions.openTaskSchedule('id', 'Cambio')}>Programar cambio</button>
    <PendingAccessScheduleDialog isOpen={Boolean(actions.scheduleDialog)} title="Cambio" value={actions.scheduleAt}
      reason={actions.scheduleReason} reasonMode={actions.dispatchReasonMode} onReasonChange={actions.setScheduleReason}
      onChange={actions.setScheduleAt} onCancel={actions.closeSchedule} onSubmit={actions.confirmSchedule} />
    <SataxisDialogHost /></>;
}

it('protege el Motivo de programación y permite descartar al confirmar', async () => {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false }, mutations: { retry: false } } });
  const router = createMemoryRouter([{ path: '*', element: <UnsavedChangesNavigationProvider>
    <QueryClientProvider client={client}><Harness /></QueryClientProvider></UnsavedChangesNavigationProvider> }]);
  render(<RouterProvider router={router} />);
  const user = userEvent.setup();
  await user.click(screen.getByRole('button', { name: 'Programar cambio' }));
  const reason = screen.getByRole('textbox', { name: /^Motivo/ }) as HTMLTextAreaElement;
  fireEvent.change(reason, { target: { value: 'Ventana de mantenimiento' } });
  await user.click(screen.getByRole('button', { name: 'Cancelar' }));
  await user.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  expect(reason.value).toBe('Ventana de mantenimiento');
  await user.click(screen.getByRole('button', { name: 'Cancelar' }));
  await user.click(await screen.findByRole('button', { name: /Descartar/ }));
  expect(screen.queryByRole('textbox', { name: /^Motivo/ })).toBeNull();
});
