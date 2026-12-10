// @vitest-environment jsdom
import type { ReactNode } from 'react';
import { act, cleanup, fireEvent, renderHook, screen } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { afterEach, expect, it, vi } from 'vitest';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { createIntegralPerson, previewIntegralPersonAccounts } from '../../api/personAbmRepository';
import type { Person } from '../../domain/types/personTypes';
import { EMPTY_PERSON_FORM } from '../domain/personFormMappers';
import { usePersonCreateForm } from './usePersonCreateForm';
import type { ReviewFormalLogicalAccounts } from '../../organization/hooks/useFormalLogicalAccountReview';

vi.mock('../../api/personAbmRepository', () => ({ createIntegralPerson: vi.fn(), previewIntegralPersonAccounts: vi.fn() }));
vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ isReady: true, operationReasonMode: 'Hidden' }),
}));

afterEach(() => { cleanup(); vi.resetAllMocks(); vi.useRealTimers(); });

const draft = {
  ...EMPTY_PERSON_FORM,
  employeeNumber: '123', firstName: 'Ana', lastName: 'Vera', email: 'ana@example.invalid',
  employmentType: 'Employee', employmentStatus: 'Active',
  organizationalAssignments: [{ clientId: 'a', organizationUnitId: 'unidad', positionId: 'posicion',
    organizationUnitPositionId: 'par', isPrimary: true }],
};

const requirement = {
  applicationId: 'app', applicationName: 'Créditos', connectorId: 'connector', connectorName: 'Directorio',
  status: 'MissingAccount' as const, proposedName: '123', nameIssue: null, previewVersion: 'v1',
  effectiveAt: '2030-03-01T10:00:00.000Z', isReturn: false,
};

function openForm(review: ReviewFormalLogicalAccounts) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const wrapper = ({ children }: { children: ReactNode }) => <QueryClientProvider client={client}>
    {children}<SataxisDialogHost />
  </QueryClientProvider>;
  return renderHook(() => usePersonCreateForm(review), { wrapper });
}

it('envía las fechas mostradas en la vista previa y la elección confirmada', async () => {
  vi.setSystemTime(new Date('2030-03-01T10:00:00.000Z'));
  vi.mocked(previewIntegralPersonAccounts).mockResolvedValue([requirement]);
  vi.mocked(createIntegralPerson).mockResolvedValue({ id: 'person' } as Person);
  const decision = { applicationId: 'app', connectorId: 'connector', isReturn: false, previewVersion: 'v1', mode: 'Deferred' as const };
  const review = vi.fn<ReviewFormalLogicalAccounts>().mockImplementation(async () => {
    vi.setSystemTime(new Date('2030-03-01T10:01:00.000Z'));
    return [decision];
  });
  const { result } = openForm(review);
  let saved: Promise<boolean> | undefined;
  act(() => { saved = result.current.handleSave(undefined, draft); });
  fireEvent.click(await screen.findByRole('button', { name: 'Crear' }));
  await act(async () => { expect(await saved).toBe(true); });

  const proposed = vi.mocked(previewIntegralPersonAccounts).mock.calls[0][0];
  expect(proposed.logicalAccountDecisions).toBeUndefined();
  expect(proposed.organizationalAssignments[0].validFrom).toBe('2030-03-01T10:00:00.000Z');
  expect(createIntegralPerson).toHaveBeenCalledOnce();
  expect(vi.mocked(createIntegralPerson).mock.calls[0][0]).toEqual({ ...proposed, logicalAccountDecisions: [decision] });
});

it('conserva el alta pendiente si se vuelve desde la revisión de Cuentas', async () => {
  vi.mocked(previewIntegralPersonAccounts).mockResolvedValue([requirement]);
  const { result } = openForm(vi.fn<ReviewFormalLogicalAccounts>().mockResolvedValue(null));
  await act(async () => { expect(await result.current.handleSave(undefined, draft)).toBe(false); });
  expect(createIntegralPerson).not.toHaveBeenCalled();
  expect(result.current.isEditing).toBe(true);
});
