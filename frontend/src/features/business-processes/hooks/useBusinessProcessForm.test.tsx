// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, RouterProvider } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import * as repository from '../api/businessProcessesRepository';
import type { BusinessProcessItem } from '../types/businessProcess.types';
import { useBusinessProcessUpdateForm } from './useBusinessProcessForm';

vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ mode: 'Governed', isReady: true, operationReasonMode: 'Optional',
    operationReasonRequiredByApproval: false }),
}));

afterEach(() => { cleanup(); vi.restoreAllMocks(); });

const id = '11111111-1111-4111-8111-111111111111';
function Form({ item }: { item: BusinessProcessItem }) {
  const form = useBusinessProcessUpdateForm(item, { isEditing: true });
  return <>
    <label>Descripción<input value={form.formData.description}
      onChange={event => form.setFormData(previous => ({ ...previous, description: event.target.value }))} /></label>
    <button onClick={() => void form.handleSave()}>Guardar</button>
    <SataxisDialogHost />
  </>;
}

it.each([null, '22222222-2222-4222-8222-222222222222', undefined])(
  'permite editar y conserva empresa %s junto al borrador y el Motivo', async companyId => {
    const item = { id, code: 'PROCESO', name: 'Proceso', description: 'Original', status: 'Active',
      rowVersion: 'version', companyId } as BusinessProcessItem;
    const update = vi.spyOn(repository, 'updateBusinessProcess')
      .mockRejectedValueOnce(new Error('Error de prueba'))
      .mockResolvedValue({ ...item, description: 'Nueva descripción' });
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    const router = createMemoryRouter([{ path: '/', element: <UnsavedChangesNavigationProvider>
      <Form item={item} />
    </UnsavedChangesNavigationProvider> }], { initialEntries: ['/'] });
    render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
    fireEvent.change(screen.getByLabelText('Descripción'), { target: { value: 'Nueva descripción' } });
    fireEvent.click(screen.getByRole('button', { name: 'Guardar' }));
    let dialog = await screen.findByRole('dialog', { name: 'Confirmar cambios' });
    fireEvent.change(within(dialog).getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Pedido del área' } });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Guardar' }));
    await waitFor(() => expect(update).toHaveBeenCalledTimes(1));
    expect((screen.getByLabelText('Descripción') as HTMLInputElement).value).toBe('Nueva descripción');
    fireEvent.click(screen.getByRole('button', { name: 'Guardar' }));
    dialog = await screen.findByRole('dialog', { name: 'Confirmar cambios' });
    expect((within(dialog).getByRole('textbox', { name: /^Motivo/ }) as HTMLTextAreaElement).value).toBe('Pedido del área');
    fireEvent.click(within(dialog).getByRole('button', { name: 'Guardar' }));
    await waitFor(() => expect(update).toHaveBeenCalledTimes(2));
    expect(update.mock.calls[1][1]).toEqual(expect.objectContaining({ companyId: companyId ?? null,
      description: 'Nueva descripción', operationReason: 'Pedido del área' }));
    client.clear();
  },
);
