// @vitest-environment jsdom
import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, useLocation } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { AccessSynchronizationPrerequisites } from './AccessSynchronizationPrerequisites';

const item = { taskId: '11111111-1111-4111-8111-111111111111', taskNumber: 'CONSULTA-FACTORING',
  status: 'Failed', message: 'Falta resolver la Cuenta receptora.' };
afterEach(cleanup);
function Destination() {
  const location = useLocation();
  return <output>{location.pathname}</output>;
}

it.each([false, true])('respeta la protección de la ficha antes de abrir la consulta: %s', async allowed => {
  const beforeNavigate = vi.fn().mockResolvedValue(allowed);
  render(<MemoryRouter initialEntries={['/persons']}><AccessSynchronizationPrerequisites items={[item]}
    beforeNavigate={beforeNavigate} /><Destination /></MemoryRouter>);
  expect(screen.getByText(item.message)).toBeTruthy();
  await userEvent.click(screen.getByRole('link', { name: item.taskNumber }));
  expect(beforeNavigate).toHaveBeenCalledTimes(1);
  expect(screen.getByRole('status').textContent).toBe(allowed ? '/access-change-tasks' : '/persons');
});

it('no muestra consultas cuando no hay bloqueantes', () => {
  render(<MemoryRouter><AccessSynchronizationPrerequisites items={[]} /></MemoryRouter>);
  expect(screen.queryByRole('region', { name: 'Consultas bloqueantes' })).toBeNull();
});
