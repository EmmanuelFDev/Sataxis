// @vitest-environment jsdom
import { act, cleanup, renderHook } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';
import { useEditableForm } from './useEditableForm';

const notifyError = vi.fn();
vi.mock('@/shared/hooks/useToastNotification', () => ({ default: () => ({ notifyError }) }));
afterEach(() => { cleanup(); vi.clearAllMocks(); });

it.each(['name', 'permissions'] as const)('restaurar %s permite guardar limpio sin confirmación ni envío en consumidores del hook común', async field => {
  const initialValues = { name: 'Original', permissions: ['leer'], operationReason: '' };
  const onSubmit = vi.fn();
  const confirmSubmission = vi.fn();
  const { result } = renderHook(() => useEditableForm({ initialValues, onSubmit, confirmSubmission, defaultIsEditing: true,
    hasSubmissionChanges: (data, initial) => data.name !== initial.name || data.permissions.join() !== initial.permissions.join() }));
  act(() => result.current.setFormData({ ...initialValues, ...(field === 'name' ? { name: 'Temporal' } : { permissions: ['leer', 'editar'] }) }));
  expect(result.current.hasUnsavedChanges).toBe(true);
  act(() => result.current.setFormData({ ...initialValues }));
  expect(result.current.hasUnsavedChanges).toBe(false);
  await act(async () => { expect(await result.current.handleSave()).toBe(true); });
  expect(result.current.isEditing).toBe(false);
  expect(onSubmit).not.toHaveBeenCalled();
  expect(confirmSubmission).not.toHaveBeenCalled();
  expect(notifyError).not.toHaveBeenCalled();
});

it('un Motivo conservado sin cambios de definición mantiene el borrador y no se envía', async () => {
  const initialValues = { name: 'Original', operationReason: '' };
  const onSubmit = vi.fn();
  const { result } = renderHook(() => useEditableForm({ initialValues, onSubmit, defaultIsEditing: true,
    hasSubmissionChanges: (data, initial) => data.name !== initial.name }));
  act(() => result.current.setFormData({ ...initialValues, operationReason: 'Motivo pendiente' }));
  await act(async () => { expect(await result.current.handleSave()).toBe(false); });
  expect(result.current.formData.operationReason).toBe('Motivo pendiente');
  expect(result.current.isEditing).toBe(true);
  expect(result.current.hasUnsavedChanges).toBe(true);
  expect(onSubmit).not.toHaveBeenCalled();
  expect(notifyError).toHaveBeenCalledWith('No hay cambios para guardar.');
});

it.each(['revocar escritura', 'retirar la ficha'] as const)(
  '%s mientras se confirma impide el envío del borrador', async (change) => {
    const original = { name: 'Original', rowVersion: 'original' };
    const draft = { ...original, name: 'Cambios sin guardar' };
    const onSubmit = vi.fn();
    let resolveConfirmation!: (data: typeof original) => void;
    const confirmSubmission = vi.fn(() => new Promise<typeof original>(resolve => { resolveConfirmation = resolve; }));
    const form = renderHook(({ canEdit }) => useEditableForm({ initialValues: original, onSubmit, confirmSubmission,
      defaultIsEditing: true, canSubmit: () => canEdit }), { initialProps: { canEdit: true } });
    act(() => form.result.current.setFormData(draft));
    let submitted!: Promise<boolean>;
    act(() => { submitted = form.result.current.handleSave(); });
    expect(confirmSubmission).toHaveBeenCalledTimes(1);

    if (change === 'revocar escritura') form.rerender({ canEdit: false });
    else form.unmount();
    await act(async () => { resolveConfirmation(draft); expect(await submitted).toBe(false); });
    expect(onSubmit).not.toHaveBeenCalled();

    if (change === 'revocar escritura') {
      expect(form.result.current.isEditing).toBe(true);
      expect(form.result.current.hasUnsavedChanges).toBe(true);
      expect(form.result.current.formData).toEqual(draft);
      await act(async () => { expect(await form.result.current.handleSave()).toBe(false); });
      expect(confirmSubmission).toHaveBeenCalledTimes(1);
    }
  },
);
