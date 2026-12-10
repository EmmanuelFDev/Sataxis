// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, expect, it, vi } from 'vitest';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { BulkDispatchReasonModal } from './BulkDispatchReasonModal';

afterEach(cleanup);

it('pide un único Motivo al lote y conserva el borrador al seguir editando', async () => {
  const onSubmit = vi.fn().mockResolvedValue(undefined);
  const onClose = vi.fn();
  render(<><BulkDispatchReasonModal count={2} mode="Required" onClose={onClose} onSubmit={onSubmit} /><SataxisDialogHost /></>);
  const user = userEvent.setup();
  expect((screen.getByRole('button', { name: 'Enviar al Worker' }) as HTMLButtonElement).disabled).toBe(true);
  fireEvent.change(screen.getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Se habilitó la ventana' } });
  await user.click(screen.getByRole('button', { name: 'Cancelar' }));
  await user.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  expect((screen.getByRole('textbox', { name: /^Motivo/ }) as HTMLTextAreaElement).value).toBe('Se habilitó la ventana');
  await user.click(screen.getByRole('button', { name: 'Enviar al Worker' }));
  await waitFor(() => expect(onSubmit).toHaveBeenCalledWith('Se habilitó la ventana'));
  expect(onClose).toHaveBeenCalledOnce();
});

it('en modo oculto envía sin texto automático', async () => {
  const onSubmit = vi.fn().mockResolvedValue(undefined);
  render(<BulkDispatchReasonModal count={1} mode="Hidden" onClose={vi.fn()} onSubmit={onSubmit} />);
  expect(screen.queryByRole('textbox', { name: /^Motivo/ })).toBeNull();
  await userEvent.setup().click(screen.getByRole('button', { name: 'Enviar al Worker' }));
  await waitFor(() => expect(onSubmit).toHaveBeenCalledWith(null));
});

it('conserva el texto y la selección cuando falla el envío', async () => {
  const onClose = vi.fn();
  const onSubmit = vi.fn().mockRejectedValue(new Error('falló'));
  render(<BulkDispatchReasonModal count={2} mode="Optional" onClose={onClose} onSubmit={onSubmit} />);
  fireEvent.change(screen.getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Reintento humano' } });
  await userEvent.setup().click(screen.getByRole('button', { name: 'Enviar al Worker' }));
  await waitFor(() => expect(onSubmit).toHaveBeenCalledOnce());
  expect((screen.getByRole('textbox', { name: /^Motivo/ }) as HTMLTextAreaElement).value).toBe('Reintento humano');
  expect(onClose).not.toHaveBeenCalled();
});

it('descarta el motivo sólo después de confirmar el cierre', async () => {
  const onClose = vi.fn();
  render(<><BulkDispatchReasonModal count={2} mode="Optional" onClose={onClose} onSubmit={vi.fn()} /><SataxisDialogHost /></>);
  fireEvent.change(screen.getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Se revisó la conexión' } });
  const user = userEvent.setup();
  await user.click(screen.getByRole('button', { name: 'Cancelar' }));
  expect(onClose).not.toHaveBeenCalled();
  await user.click(await screen.findByRole('button', { name: /Descartar/ }));
  expect(onClose).toHaveBeenCalledOnce();
});
