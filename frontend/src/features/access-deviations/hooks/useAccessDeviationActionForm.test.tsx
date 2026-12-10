// @vitest-environment jsdom
import { act, renderHook } from '@testing-library/react';
import { expect, it, vi } from 'vitest';
import { mapAccessDeviation } from '../domain/accessDeviationMapper';
import { canRemediateAccessDeviation } from '../domain/canRemediateAccessDeviation';
import { useAccessDeviationActionForm } from './useAccessDeviationActionForm';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';

vi.mock('@/shared/governed-operations/confirmOperationReason', () => ({
  confirmOperationReason: vi.fn(),
}));

const priorDecision = mapAccessDeviation({
  id: 'deviation-1',
  status: 'InReview',
  deviationType: 'UnauthorizedAccess',
  resolutionNotes: 'Motivo de una decisión anterior',
});

it('inicia una nueva decisión sin reutilizar el motivo anterior', () => {
  const submit = vi.fn().mockResolvedValue(undefined);
  const { result } = renderHook(() => useAccessDeviationActionForm({
    deviation: priorDecision, action: 'acceptrisk', onSubmit: submit,
  }));

  expect(result.current.comment).toBe('');
  expect(result.current.isDirty).toBe(false);
  act(() => result.current.handleCommentChange('Acepto el riesgo hasta la revisión'));
  expect(result.current.isDirty).toBe(true);
  act(() => result.current.handleCommentChange(''));
  expect(result.current.isDirty).toBe(false);
  expect(submit).not.toHaveBeenCalled();
});

it('no ofrece revocación directa para una cuenta huérfana sin destinatario', () => {
  expect(canRemediateAccessDeviation(priorDecision)).toBe(false);
  expect(canRemediateAccessDeviation({ ...priorDecision, personId: 'person-1', accountId: 'account-1',
    connectorId: 'connector-1', technicalRoleId: 'role-1' })).toBe(true);
});

it('pide el motivo al confirmar y usa sólo el texto humano', async () => {
  vi.mocked(confirmOperationReason).mockResolvedValueOnce('Decisión revisada por la persona responsable');
  const submit = vi.fn().mockResolvedValue(undefined);
  const { result } = renderHook(() => useAccessDeviationActionForm({
    deviation: priorDecision, action: 'acceptrisk', onSubmit: submit,
  }));

  await act(async () => { await result.current.handleSubmit(); });

  expect(confirmOperationReason).toHaveBeenCalledWith('edit', { mode: 'Required', requiredByApproval: false },
    '', expect.any(Function), expect.objectContaining({ confirmLabel: 'Guardar' }));
  expect(submit).toHaveBeenCalledWith(priorDecision, 'acceptrisk', 'Decisión revisada por la persona responsable');
});
