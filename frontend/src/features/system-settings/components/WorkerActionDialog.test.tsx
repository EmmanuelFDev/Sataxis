// @vitest-environment jsdom

import { useState } from 'react';
import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { WorkerGlobalAction } from '../../worker-operations/workerOperationsTypes';
import { WorkerActionDialog } from './WorkerActionDialog';

afterEach(cleanup);

describe('WorkerActionDialog', () => {
  it('ejecuta la acción seleccionada con el motivo confirmado', async () => {
    const onConfirm = vi.fn().mockResolvedValue(true);
    const onClose = vi.fn();
    const user = userEvent.setup();

    render(
      <ControlledWorkerActionDialog action="pause" reasonMode="Required" onConfirm={onConfirm} onClose={onClose} />,
    );

    const reason = screen.getByLabelText(/Motivo/);
    await user.clear(reason);
    await user.type(reason, 'Mantenimiento programado.');
    await user.click(screen.getByRole('button', { name: 'Pausar procesamiento' }));

    expect(onConfirm).toHaveBeenCalledWith('pause', 'Mantenimiento programado.');
    expect(onClose).toHaveBeenCalledTimes(1);
  });

  it('permanece abierto cuando la operación no se confirma', async () => {
    const onConfirm = vi.fn().mockResolvedValue(false);
    const onClose = vi.fn();
    const user = userEvent.setup();

    render(
      <ControlledWorkerActionDialog action="reload" reasonMode="Optional" onConfirm={onConfirm} onClose={onClose} />,
    );

    await user.click(screen.getByRole('button', { name: 'Recargar configuración' }));

    expect(onConfirm).toHaveBeenCalledTimes(1);
    expect(onClose).not.toHaveBeenCalled();
  });
});

function ControlledWorkerActionDialog({ action, reasonMode, onConfirm, onClose }: {
  action: WorkerGlobalAction;
  reasonMode: 'Hidden' | 'Optional' | 'Required';
  onConfirm: (action: WorkerGlobalAction, reason: string) => Promise<boolean>;
  onClose: () => void;
}) {
  const [reason, setReason] = useState('');
  return <WorkerActionDialog action={action} busy={false} reason={reason} reasonMode={reasonMode}
    onReasonChange={setReason} onConfirm={onConfirm} onClose={onClose} />;
}
