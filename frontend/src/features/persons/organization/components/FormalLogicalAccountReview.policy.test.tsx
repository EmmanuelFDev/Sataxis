// @vitest-environment jsdom
import { useState } from 'react';
import { cleanup, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, Link, RouterProvider } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import { useEditableForm } from '@/shared/hooks/useEditableForm';
import type { LogicalAccountRequirementPreview } from '@/shared/governed-operations/approvalPreview';
import type { LogicalAccountRequirementDecision } from '@/shared/governed-operations/logicalAccountRequirement';
import { useFormalLogicalAccountReview } from '../hooks/useFormalLogicalAccountReview';
import { FormalLogicalAccountReview, LogicalAccountReviewButton } from './FormalLogicalAccountReview';

vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ isReady: true, operationReasonMode: 'Optional', operationReasonRequiredByApproval: false }),
}));

const candidate = { accountId: 'cuenta-1', username: 'ana', domain: 'COMERCIAL', canLinkAutomatically: true };
const base: LogicalAccountRequirementPreview = {
  applicationId: 'app', applicationName: 'Gestión Comercial', connectorId: 'sql', connectorName: 'SQL Comercial',
  technicalConnectionId: 'conexion', technicalConnectionName: 'Conexión Comercial',
  effectiveAt: '2030-01-01T00:00:00Z', isReturn: false, status: 'ReusableAccount',
  proposedName: 'ana', nameIssue: null, previewVersion: 'v1', reusableAccountId: 'cuenta-1', candidates: [candidate],
};

beforeEach(() => {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  vi.stubGlobal('IntersectionObserver', class { observe() {} unobserve() {} disconnect() {} });
  vi.stubGlobal('matchMedia', () => ({ matches: false, addEventListener() {}, removeEventListener() {} }));
  vi.spyOn(api, 'raw').mockResolvedValue({ users: { items: [], total: 0, page: 1, pageSize: 30 }, selected: null });
});
afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });

function setup(initial: LogicalAccountRequirementPreview, save = vi.fn().mockResolvedValue(undefined)) {
  const accepted = vi.fn();
  function Scenario() {
    const review = useFormalLogicalAccountReview();
    const [row, setRow] = useState(initial);
    const [decisions, setDecisions] = useState<LogicalAccountRequirementDecision[]>([]);
    const form = useEditableForm({ initialValues: { name: 'Original' }, defaultIsEditing: true, mode: 'create',
      hasAdditionalChanges: review.hasChanges, confirmSubmission: async data => data,
      onSubmit: async () => { await save(decisions); review.clear(); },
    });
    const receive = (value: LogicalAccountRequirementDecision[] | null) => {
      if (value) { setDecisions(value); accepted(value); }
    };
    return <>
      <button onClick={() => { void review.review([row]).then(receive); }}>Preparar</button>
      <button onClick={() => { void review.review([]).then(receive); }}>Sin necesidad de Cuenta</button>
      <LogicalAccountReviewButton visible={review.hasReviewedAccounts} onReview={() => { void review.reconsider().then(receive); }} />
      <button onClick={() => setRow({ ...row, previewVersion: 'v2' })}>Cambiar versión</button>
      <button onClick={() => { void form.handleSave(); }}>Guardar operación</button>
      <button onClick={() => { void form.handleCancel(); }}>Cancelar operación</button>
      <output aria-label="Resumen">{review.describe(decisions)}</output>
      <output aria-label="Estado del borrador">{form.isDirty ? 'Modificado' : 'Limpio'}</output>
      <Link to="/otra">Salir</Link>
      {review.rows && <FormalLogicalAccountReview rows={review.rows} previous={review.previous} complete={review.complete} />}
    </>;
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const router = createMemoryRouter([
    { path: '/', element: <UnsavedChangesNavigationProvider><Scenario /><SataxisDialogHost /></UnsavedChangesNavigationProvider> },
    { path: '/otra', element: <p>Otra pantalla</p> },
  ]);
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  return { accepted, router, save };
}
const review = () => within(screen.getByRole('dialog', { name: 'Cuentas para los accesos' }));
const group = () => within(review().getByRole('radiogroup', { name: 'Resolución de Gestión Comercial / SQL Comercial' }));
const accountSelect = () => review().getByRole('combobox', { name: 'Cuenta existente de Gestión Comercial / SQL Comercial' });

it.each([
  ['comodín', 'La política de nombres contiene un comodín y no permite generar un nombre exacto.'],
  ['expresión regular', 'La política de nombres usa una expresión regular no generable.'],
  ['política deshabilitada', 'La política de nombres está deshabilitada.'],
  ['nombre inválido', 'El nombre propuesto no es válido para el Conector.'],
  ['colisión', 'El nombre propuesto ya pertenece a otra Cuenta.'],
])('muestra el impedimento accionable %s y oculta creación automática inválida', async (_case, nameIssue) => {
  const { accepted } = setup({ ...base, status: 'MissingAccount', proposedName: null,
    reusableAccountId: null, candidates: [], nameIssue });
  const user = userEvent.setup();
  await user.click(screen.getByRole('button', { name: 'Preparar' }));
  expect(review().getByText(nameIssue)).toBeTruthy();
  expect(group().queryByRole('radio', { name: /Regla automática/ })).toBeNull();
  expect(group().getByRole('radio', { name: /Crear cuenta nueva/ })).toBeTruthy();
  await user.click(group().getByRole('radio', { name: /Resolver después/ }));
  await user.click(review().getByRole('button', { name: 'Continuar' }));
  expect(accepted).toHaveBeenCalledWith([expect.objectContaining({ applicationId: 'app', connectorId: 'sql', mode: 'Deferred' })]);
});

it('omite el aviso redundante de Cuenta principal faltante cuando no hay cuenta ni regla generable', async () => {
  const { accepted } = setup({ ...base, status: 'MissingAccount', proposedName: null,
    reusableAccountId: null, candidates: [], nameIssue: 'La Identidad no tiene una Cuenta principal definida.' });
  const user = userEvent.setup();
  await user.click(screen.getByRole('button', { name: 'Preparar' }));
  expect(review().queryByText('La Identidad no tiene una Cuenta principal definida.')).toBeNull();
  await user.click(group().getByRole('radio', { name: /Resolver después/ }));
  await user.click(review().getByRole('button', { name: 'Continuar' }));
  expect(accepted).toHaveBeenCalledWith([expect.objectContaining({ applicationId: 'app', connectorId: 'sql', mode: 'Deferred' })]);
});

it('reutiliza la candidata única sin diálogo ni resumen adicional y permite revisar o volver al valor automático', async () => {
  const { accepted } = setup({ ...base, automaticExistingLink: true });
  const user = userEvent.setup();
  await user.click(screen.getByRole('button', { name: 'Preparar' }));
  expect(screen.queryByRole('dialog', { name: 'Cuentas para los accesos' })).toBeNull();
  expect(accepted).toHaveBeenCalledWith([expect.objectContaining({ mode: 'Reuse', existingAccountId: 'cuenta-1' })]);
  const summary = screen.getByLabelText('Resumen').textContent;
  expect(summary).toBe('');
  expect(screen.getByLabelText('Estado del borrador').textContent).toBe('Limpio');
  await user.click(screen.getByRole('button', { name: 'Revisar Cuentas receptoras' }));
  expect(group().getByRole('radio', { name: /Usar cuenta existente/ }).getAttribute('aria-checked')).toBe('true');
  expect(review().getAllByText('COMERCIAL\\ana').length).toBeGreaterThan(0);
  expect(review().getByText(/Conexión Comercial/)).toBeTruthy();
  await user.click(group().getByRole('radio', { name: /Resolver después/ }));
  await user.click(review().getByRole('button', { name: 'Continuar' }));
  expect(screen.getByLabelText('Estado del borrador').textContent).toBe('Modificado');
  await user.click(screen.getByRole('button', { name: 'Revisar Cuentas receptoras' }));
  expect(group().getByRole('radio', { name: /Resolver después/ }).getAttribute('aria-checked')).toBe('true');
  await user.click(group().getByRole('radio', { name: /Usar cuenta existente/ }));
  await user.click(review().getByRole('button', { name: 'Continuar' }));
  expect(screen.getByLabelText('Estado del borrador').textContent).toBe('Limpio');
  await user.click(screen.getByRole('link', { name: 'Salir' }));
  await screen.findByText('Otra pantalla');
  expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull();
});

it('exige resolución explícita y protege sólo las decisiones de Cuenta ante navegación y guardado fallido', async () => {
  const save = vi.fn().mockRejectedValueOnce(new Error('Conflicto')).mockResolvedValueOnce(undefined);
  const { router } = setup({ ...base, automaticExistingLink: false }, save);
  const user = userEvent.setup();
  await user.click(screen.getByRole('button', { name: 'Preparar' }));
  expect(review().getByRole('button', { name: 'Continuar' })).toHaveProperty('disabled', true);
  await user.click(group().getByRole('radio', { name: /Usar cuenta existente/ }));
  await user.click(review().getByRole('button', { name: 'Continuar' }));
  await user.click(screen.getByRole('button', { name: 'Guardar operación' }));
  await waitFor(() => expect(save).toHaveBeenCalledTimes(1));
  expect(screen.getByLabelText('Estado del borrador').textContent).toBe('Modificado');
  await user.click(screen.getByRole('link', { name: 'Salir' }));
  let discard = await screen.findByRole('dialog', { name: 'Cambios sin guardar' });
  expect(screen.getAllByRole('dialog', { name: 'Cambios sin guardar' })).toHaveLength(1);
  await user.click(within(discard).getByRole('button', { name: 'Seguir editando' }));
  expect(router.state.location.pathname).toBe('/');
  expect(screen.getByLabelText('Resumen').textContent).toContain('Reutilizar Cuenta existente: COMERCIAL\\ana');
  await user.click(screen.getByRole('button', { name: 'Revisar Cuentas receptoras' }));
  expect(group().getByRole('radio', { name: /Usar cuenta existente/ }).getAttribute('aria-checked')).toBe('true');
  await user.click(review().getByRole('button', { name: 'Volver' }));
  expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull();
  await user.click(screen.getByRole('button', { name: 'Guardar operación' }));
  await waitFor(() => expect(save).toHaveBeenCalledTimes(2));
  expect(screen.getByLabelText('Estado del borrador').textContent).toBe('Limpio');
  await user.click(screen.getByRole('button', { name: 'Preparar' }));
  await user.click(group().getByRole('radio', { name: /Usar cuenta existente/ }));
  await user.click(review().getByRole('button', { name: 'Continuar' }));
  await user.click(screen.getByRole('button', { name: 'Cancelar operación' }));
  discard = await screen.findByRole('dialog', { name: 'Cambios sin guardar' });
  await user.click(within(discard).getByRole('button', { name: 'Seguir editando' }));
  expect(screen.getByLabelText('Estado del borrador').textContent).toBe('Modificado');
  await user.click(screen.getByRole('button', { name: 'Sin necesidad de Cuenta' }));
  await user.click(screen.getByRole('link', { name: 'Salir' }));
  await screen.findByText('Otra pantalla');
});

it('distingue Cuentas del mismo nombre por dominio y exige revisar una versión nueva sin perder la selección', async () => {
  const { accepted } = setup({ ...base, status: 'AmbiguousAccount', reusableAccountId: null, proposedName: null,
    candidates: [candidate, { ...candidate, accountId: 'cuenta-2', domain: 'VENTAS' }], automaticExistingLink: false });
  const user = userEvent.setup();
  await user.click(screen.getByRole('button', { name: 'Preparar' }));
  await user.click(group().getByRole('radio', { name: /Usar cuenta existente/ }));
  expect(group().queryByRole('radio', { name: /Regla automática/ })).toBeNull();
  expect(review().getByRole('button', { name: 'Continuar' })).toHaveProperty('disabled', true);
  expect(review().getByRole('option', { name: 'COMERCIAL\\ana · SQL Comercial · Conexión Comercial' })).toBeTruthy();
  await user.selectOptions(accountSelect(), 'cuenta-2');
  await user.click(review().getByRole('button', { name: 'Volver' }));
  const discard = await screen.findByRole('dialog', { name: 'Cambios sin guardar' });
  await user.click(within(discard).getByRole('button', { name: 'Seguir editando' }));
  expect(accountSelect()).toHaveProperty('value', 'cuenta-2');
  await user.click(review().getByRole('button', { name: 'Continuar' }));
  await user.click(screen.getByRole('button', { name: 'Cambiar versión' }));
  await user.click(screen.getByRole('button', { name: 'Preparar' }));
  expect(group().getByRole('radio', { name: /Usar cuenta existente/ }).getAttribute('aria-checked')).toBe('true');
  expect(accountSelect()).toHaveProperty('value', 'cuenta-2');
  await user.click(review().getByRole('button', { name: 'Continuar' }));
  expect(accepted).toHaveBeenLastCalledWith([expect.objectContaining({ previewVersion: 'v2', mode: 'Reuse', existingAccountId: 'cuenta-2' })]);
  expect(screen.getByLabelText('Resumen').textContent).toContain('VENTAS\\ana');
});

it('retira el estado modificado cuando una nueva propuesta ya no necesita resolver Cuentas', async () => {
  setup({ ...base, automaticExistingLink: false });
  const user = userEvent.setup();
  await user.click(screen.getByRole('button', { name: 'Preparar' }));
  await user.click(group().getByRole('radio', { name: /Usar cuenta existente/ }));
  await user.click(review().getByRole('button', { name: 'Continuar' }));
  expect(screen.getByLabelText('Estado del borrador').textContent).toBe('Modificado');
  await user.click(screen.getByRole('button', { name: 'Sin necesidad de Cuenta' }));
  expect(screen.getByLabelText('Estado del borrador').textContent).toBe('Limpio');
  await user.click(screen.getByRole('link', { name: 'Salir' }));
  await screen.findByText('Otra pantalla');
  expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull();
});
