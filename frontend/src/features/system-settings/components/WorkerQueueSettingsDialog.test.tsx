// @vitest-environment jsdom

import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { WorkerQueueSettingsDialog } from './WorkerQueueSettingsDialog';

const queue = {
  queueName: 'reports',
  enabled: true,
  maxConcurrency: 2,
  priorityWeight: 70,
  maxAttempts: 3,
  retryDelaySeconds: 180,
  timeoutMinutes: 60,
};

afterEach(cleanup);

describe('WorkerQueueSettingsDialog', () => {
  it('confirma el formulario completo como un único cambio local de la cola', async () => {
    const onAccept = vi.fn();
    const onClose = vi.fn();
    const user = userEvent.setup();
    render(
      <WorkerQueueSettingsDialog
        queue={queue}
        title="Reportes"
        description="Generación y exportación de informes."
        onAccept={onAccept}
        onClose={onClose}
      />,
    );

    const concurrency = screen.getByLabelText('Concurrencia');
    await user.clear(concurrency);
    await user.type(concurrency, '4');
    await user.click(screen.getByRole('button', { name: 'Aceptar' }));

    expect(onAccept).toHaveBeenCalledWith({
      maxConcurrency: 4,
      priorityWeight: 70,
      maxAttempts: 3,
      retryDelaySeconds: 180,
      timeoutMinutes: 60,
    });
    expect(onClose).toHaveBeenCalledTimes(1);
  });

  it('mantiene abierto el formulario cuando un valor está fuera de rango', async () => {
    const onAccept = vi.fn();
    const onClose = vi.fn();
    const user = userEvent.setup();
    render(
      <WorkerQueueSettingsDialog
        queue={queue}
        title="Reportes"
        description="Generación y exportación de informes."
        onAccept={onAccept}
        onClose={onClose}
      />,
    );

    const attempts = screen.getByLabelText('Intentos');
    await user.clear(attempts);
    await user.type(attempts, '21');
    await user.click(screen.getByRole('button', { name: 'Aceptar' }));

    expect(screen.getByText('Ingresá un valor entre 1 y 20.')).toBeTruthy();
    expect(onAccept).not.toHaveBeenCalled();
    expect(onClose).not.toHaveBeenCalled();
  });
});
