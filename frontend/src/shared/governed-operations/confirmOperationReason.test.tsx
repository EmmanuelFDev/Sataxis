// @vitest-environment jsdom
import { useState } from 'react';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { confirmOperationReason, operationReasonConfirmation, type OperationReasonPolicy } from './confirmOperationReason';
import { useEditableForm } from '@/shared/hooks/useEditableForm';

afterEach(cleanup);

function Example({ policy, onConfirmed }: { policy: OperationReasonPolicy; onConfirmed: (value: string) => void }) {
  const [reason, setReason] = useState('');
  return <>
    <button onClick={() => void confirmOperationReason('edit', policy, reason, setReason).then(value => {
      if (value !== null) onConfirmed(value);
    })}>Guardar cambios</button>
    <SataxisDialogHost />
  </>;
}

it('exige un Motivo no blanco en el mismo diálogo y conserva el borrador al volver', async () => {
  const save = vi.fn();
  render(<Example policy={{ mode: 'Required', requiredByApproval: true }} onConfirmed={save} />);
  fireEvent.click(screen.getByRole('button', { name: 'Guardar cambios' }));
  let dialog = await screen.findByRole('dialog', { name: 'Confirmar cambios' });
  const input = within(dialog).getByRole('textbox', { name: /^Motivo/ });
  expect(input.getAttribute('maxlength')).toBe('4000');
  fireEvent.change(input, { target: { value: '   ' } });
  expect(within(dialog).getByRole('button', { name: 'Guardar' }).hasAttribute('disabled')).toBe(true);
  fireEvent.change(input, { target: { value: 'Solicitud humana' } });
  fireEvent.click(within(dialog).getByRole('button', { name: 'Volver' }));
  expect(save).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('button', { name: 'Guardar cambios' }));
  dialog = await screen.findByRole('dialog', { name: 'Confirmar cambios' });
  expect((within(dialog).getByRole('textbox', { name: /^Motivo/ }) as HTMLTextAreaElement).value).toBe('Solicitud humana');
  fireEvent.click(within(dialog).getByRole('button', { name: 'Guardar' }));
  await vi.waitFor(() => expect(save).toHaveBeenCalledWith('Solicitud humana'));
});

it('confirma sin campo ni texto automático cuando el modo es oculto', async () => {
  const save = vi.fn();
  render(<Example policy={{ mode: 'Hidden', requiredByApproval: false }} onConfirmed={save} />);
  fireEvent.click(screen.getByRole('button', { name: 'Guardar cambios' }));
  const dialog = await screen.findByRole('dialog', { name: 'Confirmar cambios' });
  expect(within(dialog).queryByRole('textbox', { name: /^Motivo/ })).toBeNull();
  fireEvent.click(within(dialog).getByRole('button', { name: 'Guardar' }));
  await vi.waitFor(() => expect(save).toHaveBeenCalledWith(''));
});

it('presenta el Motivo opcional y una confirmación específica con el patrón canónico', async () => {
  render(<>
    <button onClick={() => void confirmOperationReason(
      'edit',
      { mode: 'Optional', requiredByApproval: false },
      '',
      () => {},
      { title: 'Confirmar: Hacer principal', message: '¿Hacer principal?', confirmLabel: 'Guardar' },
    )}>Abrir confirmación</button>
    <SataxisDialogHost />
  </>);

  fireEvent.click(screen.getByRole('button', { name: 'Abrir confirmación' }));
  const dialog = await screen.findByRole('dialog', { name: 'Hacer principal' });
  expect(within(dialog).queryByText('¿Hacer principal?')).toBeNull();
  expect(within(dialog).getByRole('textbox', { name: 'Motivo (opcional)' })).toBeTruthy();
  const optional = within(dialog).getByText('(opcional)');
  expect(optional.className).toContain('ml-1 font-normal text-secondary-color');
  expect(within(dialog).getByRole('button', { name: 'Volver' }).className).toContain('h-8');
  expect(within(dialog).getByRole('button', { name: 'Guardar' }).className).toContain('h-8');
});

it('conserva un Motivo ya escrito si cambia a oculto antes de confirmar', async () => {
  const save = vi.fn();
  const view = render(<Example policy={{ mode: 'Optional', requiredByApproval: false }} onConfirmed={save} />);
  fireEvent.click(screen.getByRole('button', { name: 'Guardar cambios' }));
  let dialog = await screen.findByRole('dialog', { name: 'Confirmar cambios' });
  fireEvent.change(within(dialog).getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Motivo previo' } });
  fireEvent.click(within(dialog).getByRole('button', { name: 'Volver' }));
  view.rerender(<Example policy={{ mode: 'Hidden', requiredByApproval: false }} onConfirmed={save} />);
  fireEvent.click(screen.getByRole('button', { name: 'Guardar cambios' }));
  dialog = await screen.findByRole('dialog', { name: 'Confirmar cambios' });
  expect(within(dialog).queryByRole('textbox', { name: /^Motivo/ })).toBeNull();
  fireEvent.click(within(dialog).getByRole('button', { name: 'Guardar' }));
  await vi.waitFor(() => expect(save).toHaveBeenCalledWith('Motivo previo'));
});

type Draft = { name: string; reason: string };
function EditableExample({ policy, onSubmit }: { policy: OperationReasonPolicy | null; onSubmit: (data: Draft) => void }) {
  const form = useEditableForm<Draft>({
    initialValues: { name: 'Original', reason: '' }, defaultIsEditing: true, onSubmit,
    confirmSubmission: operationReasonConfirmation(() => policy, data => data.reason,
      (data, reason) => ({ ...data, reason })),
  });
  return <>
    <input aria-label="Nombre" value={form.formData.name}
      onChange={event => form.setFormData(previous => ({ ...previous, name: event.target.value }))} />
    <button onClick={() => void form.handleSave()}>Guardar cambios</button>
    <SataxisDialogHost />
  </>;
}

it('una regla que pasa a obligatoria con la confirmación abierta impide enviar el borrador vacío', async () => {
  const save = vi.fn();
  const view = render(<EditableExample policy={{ mode: 'Optional', requiredByApproval: false }} onSubmit={save} />);
  fireEvent.change(screen.getByRole('textbox', { name: 'Nombre' }), { target: { value: 'Borrador conservado' } });
  fireEvent.click(screen.getByRole('button', { name: 'Guardar cambios' }));
  const oldDialog = await screen.findByRole('dialog');
  view.rerender(<EditableExample policy={{ mode: 'Required', requiredByApproval: true }} onSubmit={save} />);
  fireEvent.click(within(oldDialog).getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
  expect(save).not.toHaveBeenCalled();
  expect((screen.getByRole('textbox', { name: 'Nombre' }) as HTMLInputElement).value).toBe('Borrador conservado');
  fireEvent.click(screen.getByRole('button', { name: 'Guardar cambios' }));
  const current = await screen.findByRole('dialog');
  expect(within(current).getByRole('button', { name: 'Guardar' }).hasAttribute('disabled')).toBe(true);
  fireEvent.change(within(current).getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Motivo con la regla nueva' } });
  fireEvent.click(within(current).getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(save).toHaveBeenCalledWith({ name: 'Borrador conservado', reason: 'Motivo con la regla nueva' }));
});

it('una consulta de política en curso no envía la confirmación anterior y conserva el Motivo escrito', async () => {
  const save = vi.fn();
  const view = render(<EditableExample policy={{ mode: 'Optional', requiredByApproval: false }} onSubmit={save} />);
  fireEvent.change(screen.getByRole('textbox', { name: 'Nombre' }), { target: { value: 'Borrador' } });
  fireEvent.click(screen.getByRole('button', { name: 'Guardar cambios' }));
  const oldDialog = await screen.findByRole('dialog');
  fireEvent.change(within(oldDialog).getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Texto conservado durante el refresco' } });
  view.rerender(<EditableExample policy={null} onSubmit={save} />);
  fireEvent.click(within(oldDialog).getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
  expect(save).not.toHaveBeenCalled();
  view.rerender(<EditableExample policy={{ mode: 'Required', requiredByApproval: true }} onSubmit={save} />);
  fireEvent.click(screen.getByRole('button', { name: 'Guardar cambios' }));
  const current = await screen.findByRole('dialog');
  expect((within(current).getByRole('textbox', { name: /^Motivo/ }) as HTMLTextAreaElement).value).toBe('Texto conservado durante el refresco');
  fireEvent.click(within(current).getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(save).toHaveBeenCalledOnce());
});
