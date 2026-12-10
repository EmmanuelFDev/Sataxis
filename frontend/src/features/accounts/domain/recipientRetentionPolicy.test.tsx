// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { confirmRecipientRetentionReview, requiresRecipientRetentionReview } from './recipientRetentionPolicy';

afterEach(cleanup);

it.each([['Review', true], ['Save', false]] as const)('confirma una sola elección con el Motivo requerido (%s)', async (choice, review) => {
  const finished = vi.fn(); const reasonChanged = vi.fn();
  render(<><button onClick={() => void confirmRecipientRetentionReview({ mode: 'Required', requiredByApproval: false }, '', reasonChanged).then(finished)}>Guardar Conector</button><SataxisDialogHost /></>);
  fireEvent.click(screen.getByText('Guardar Conector'));
  const dialog = await screen.findByRole('dialog', { name: 'Revisar vínculos existentes' });
  fireEvent.change(within(dialog).getByRole('combobox'), { target: { value: choice } });
  fireEvent.click(within(dialog).getByRole('button', { name: 'Guardar' }));
  expect(finished).not.toHaveBeenCalled();
  fireEvent.change(within(dialog).getByRole('textbox'), { target: { value: 'Cambio de regla acordado' } });
  fireEvent.click(within(dialog).getByRole('button', { name: 'Guardar' }));
  await vi.waitFor(() => expect(finished).toHaveBeenCalledExactlyOnceWith({ review, reason: 'Cambio de regla acordado' }));
  expect(reasonChanged).toHaveBeenCalledWith('Cambio de regla acordado');
});

it.each(['Escape', 'Seguir editando'])('cancela sin enviar y conserva el Motivo ingresado (%s)', async cancel => {
  const finished = vi.fn(); const changed = vi.fn();
  render(<><button onClick={() => void confirmRecipientRetentionReview({ mode: 'Optional', requiredByApproval: false }, 'Motivo anterior', changed).then(finished)}>Guardar Conector</button><SataxisDialogHost /></>);
  fireEvent.click(screen.getByText('Guardar Conector'));
  const dialog = await screen.findByRole('dialog', { name: 'Revisar vínculos existentes' });
  fireEvent.change(within(dialog).getByRole('textbox'), { target: { value: 'Motivo conservado' } });
  if (cancel === 'Escape') fireEvent.keyDown(dialog, { key: 'Escape' });
  else fireEvent.click(within(dialog).getByRole('button', { name: cancel }));
  await vi.waitFor(() => expect(finished).toHaveBeenCalledExactlyOnceWith(null));
  expect(changed).toHaveBeenCalledWith('Motivo conservado');
});

it('pregunta únicamente al pasar del efectivo Conservar a Retirar', () => {
  expect(requiresRecipientRetentionReview('Keep', 'Retire')).toBe(true);
  for (const [before, after] of [['Retire', 'Retire'], ['Keep', 'Keep'], ['Retire', 'Keep'], [undefined, 'Retire']])
    expect(requiresRecipientRetentionReview(before, after)).toBe(false);
});
