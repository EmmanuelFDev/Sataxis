// @vitest-environment jsdom
import { useState } from 'react';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, Link, RouterProvider } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import type { LogicalAccountRequirementPreview } from '@/shared/governed-operations/approvalPreview';
import type { LogicalAccountRequirementDecision } from '@/shared/governed-operations/logicalAccountRequirement';
import { useFormalLogicalAccountReview } from '../hooks/useFormalLogicalAccountReview';
import { FormalLogicalAccountReview } from './FormalLogicalAccountReview';

vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ isReady: true, operationReasonMode: 'Required', operationReasonRequiredByApproval: true }),
}));

const originalScroll = Object.getOwnPropertyDescriptor(HTMLElement.prototype, 'scrollIntoView');
beforeEach(() => {
  Object.defineProperty(HTMLElement.prototype, 'scrollIntoView', { configurable: true, value: vi.fn() });
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  vi.stubGlobal('IntersectionObserver', class { observe() {} unobserve() {} disconnect() {} });
  vi.stubGlobal('matchMedia', () => ({ matches: false, addEventListener() {}, removeEventListener() {} }));
});
afterEach(() => {
  cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals();
  if (originalScroll) Object.defineProperty(HTMLElement.prototype, 'scrollIntoView', originalScroll);
  else Reflect.deleteProperty(HTMLElement.prototype, 'scrollIntoView');
});

it('conserva tres decisiones distintas, el destinatario y el alta manual inline sin abrir un cuarto modal', async () => {
  const primary = { id: 'principal', username: 'responsable.aplicacion', eligible: true };
  const chosen = { id: 'elegido', username: 'operador.elegido', eligible: true };
  vi.spyOn(api, 'raw').mockResolvedValue({ users: { items: [primary, chosen], total: 2, page: 1, pageSize: 30 }, selected: primary });
  const rows: LogicalAccountRequirementPreview[] = ['Automática', 'Manual', 'Diferida'].map((applicationName, index) => ({
    applicationId: `app-${index}`, applicationName, connectorId: `conector-${index}`, connectorName: 'Conector',
    effectiveAt: '2030-01-01T00:00:00Z', isReturn: index === 2, status: 'MissingAccount',
    proposedName: `nombre-${index}`, nameIssue: null, previewVersion: `version-${index}`,
    suggestedAssignee: { id: primary.id, label: primary.username },
  }));
  const completed = vi.fn<(decisions: LogicalAccountRequirementDecision[] | null) => void>();
  function Scenario() {
    const [draft, setDraft] = useState('Original');
    useUnsavedChangesGuard(draft !== 'Original', false, { blockStateChanges: true, registerBeforeClose: false });
    const review = useFormalLogicalAccountReview();
    return <>
      <input aria-label="Borrador de la operación" value={draft} onChange={event => setDraft(event.target.value)} />
      <Link to="/otra">Otra pantalla</Link>
      <button onClick={() => { void review.review(rows).then(completed); }}>Revisar Cuentas</button>
      {review.rows && <FormalLogicalAccountReview rows={review.rows} previous={review.previous} complete={review.complete} />}
    </>;
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const router = createMemoryRouter([
    { path: '/', element: <UnsavedChangesNavigationProvider><Scenario /><SataxisDialogHost /></UnsavedChangesNavigationProvider> },
    { path: '/otra', element: <p>Otra pantalla abierta</p> },
  ]);
  render(<QueryClientProvider client={client}><RouterProvider router={router} /></QueryClientProvider>);
  const user = userEvent.setup();
  fireEvent.change(screen.getByRole('textbox', { name: 'Borrador de la operación' }), { target: { value: 'Operación sin guardar' } });
  await user.click(screen.getByRole('button', { name: 'Revisar Cuentas' }));

  const review = () => within(screen.getByRole('dialog', { name: 'Cuentas para los accesos' }));
  const automaticGroup = () => within(review().getByRole('radiogroup', { name: 'Resolución de Automática / Conector' }));
  const manualGroup = () => within(review().getByRole('radiogroup', { name: 'Resolución de Manual / Conector' }));
  const deferredGroup = () => within(review().getByRole('radiogroup', { name: 'Resolución de Retorno · Diferida / Conector' }));

  await user.click(automaticGroup().getByRole('radio', { name: /Crear nombre-0/ }));
  await user.click(deferredGroup().getByRole('radio', { name: /Resolver después/ }));
  const assignee = () => review().getByRole('combobox', { name: 'Responsable de Retorno · Diferida / Conector' });
  await waitFor(() => expect(assignee().textContent).toContain(primary.username));
  fireEvent.keyDown(assignee(), { key: 'ArrowDown' });
  fireEvent.keyDown(await screen.findByRole('option', { name: chosen.username }), { key: 'Enter' });
  await waitFor(() => expect(assignee().textContent).toContain(chosen.username));

  // Alta manual inline: NO abre otro diálogo
  await user.click(manualGroup().getByRole('radio', { name: /Crear cuenta nueva/ }));
  expect(screen.queryByRole('dialog', { name: 'Definir Cuenta manual' })).toBeNull();
  const manualSection = within(review().getByRole('region', { name: 'Manual / Conector' }));
  fireEvent.change(manualSection.getByRole('textbox', { name: /Nombre de usuario/ }), { target: { value: 'cuenta-manual' } });
  fireEvent.change(manualSection.getByRole('textbox', { name: 'Dominio / ámbito' }), { target: { value: 'LAB' } });
  await user.click(manualSection.getByRole('button', { name: 'Más opciones' }));
  fireEvent.change(manualSection.getByRole('textbox', { name: 'Observaciones' }), { target: { value: 'Cuenta del escenario' } });
  fireEvent.change(manualSection.getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Preparar receptor manual' } });

  await user.click(review().getByRole('button', { name: 'Volver' }));
  let discard = await screen.findByRole('dialog', { name: 'Cambios sin guardar' });
  expect(screen.getAllByRole('dialog', { name: 'Cambios sin guardar' })).toHaveLength(1);
  await user.click(within(discard).getByRole('button', { name: 'Seguir editando' }));
  expect(manualSection.getByRole('textbox', { name: /Nombre de usuario/ })).toHaveProperty('value', 'cuenta-manual');
  expect(manualSection.getByRole('textbox', { name: 'Dominio / ámbito' })).toHaveProperty('value', 'LAB');
  expect(manualSection.getByRole('textbox', { name: 'Observaciones' })).toHaveProperty('value', 'Cuenta del escenario');

  await user.click(review().getByRole('button', { name: 'Continuar' }));
  await waitFor(() => expect(completed).toHaveBeenCalledExactlyOnceWith([
    { applicationId: 'app-0', connectorId: 'conector-0', isReturn: false, previewVersion: 'version-0', mode: 'Automatic' },
    { applicationId: 'app-1', connectorId: 'conector-1', isReturn: false, previewVersion: 'version-1', mode: 'Manual',
      manualAccount: { username: 'cuenta-manual', domain: 'LAB', notes: 'Cuenta del escenario', isPrivileged: false, isMainAccount: false, reason: 'Preparar receptor manual' } },
    { applicationId: 'app-2', connectorId: 'conector-2', isReturn: true, previewVersion: 'version-2', mode: 'Deferred', assignedUserId: chosen.id },
  ]));

  // La revisión confirmada vuelve limpia; cerrarla conserva el borrador del contenedor.
  await user.click(screen.getByRole('button', { name: 'Revisar Cuentas' }));
  await screen.findByRole('dialog', { name: 'Cuentas para los accesos' });
  await user.click(review().getByRole('button', { name: 'Volver' }));
  await waitFor(() => expect(completed).toHaveBeenLastCalledWith(null));
  expect(screen.queryByRole('dialog', { name: 'Cambios sin guardar' })).toBeNull();
  expect(screen.getByRole('textbox', { name: 'Borrador de la operación' })).toHaveProperty('value', 'Operación sin guardar');
  await user.click(screen.getByRole('link', { name: 'Otra pantalla' }));
  discard = await screen.findByRole('dialog', { name: 'Cambios sin guardar' });
  await user.click(within(discard).getByRole('button', { name: 'Seguir editando' }));
  expect(router.state.location.pathname).toBe('/');
  await user.click(screen.getByRole('link', { name: 'Otra pantalla' }));
  discard = await screen.findByRole('dialog', { name: 'Cambios sin guardar' });
  await user.click(within(discard).getByRole('button', { name: 'Descartar' }));
  await screen.findByText('Otra pantalla abierta');
  client.clear();
});

it('agrupa aplicaciones que comparten Conector en una sola tarjeta y permite definir una cuenta manual compartida o separar por app', async () => {
  const rows: LogicalAccountRequirementPreview[] = ['Banca Operativa', '811-Workplace', 'AD Empresarial'].map((applicationName, index) => ({
    applicationId: `app-${index}`,
    applicationName,
    connectorId: 'ad-nova',
    connectorName: 'Windows AD Nova.com.ar',
    technicalConnectionId: 'conn-ad',
    technicalConnectionName: 'Windows AD Nova.com.ar',
    effectiveAt: '2030-01-01T00:00:00Z',
    isReturn: false,
    status: 'MissingAccount',
    proposedName: null,
    nameIssue: 'La Identidad no tiene una Cuenta principal definida.',
    previewVersion: `v-${index}`,
  }));
  const completed = vi.fn<(decisions: LogicalAccountRequirementDecision[] | null) => void>();
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(
    <QueryClientProvider client={client}>
      <FormalLogicalAccountReview rows={rows} previous={[]} complete={completed} step1Label="Puesto" />
      <SataxisDialogHost />
    </QueryClientProvider>,
  );
  const user = userEvent.setup();
  const dialog = within(screen.getByRole('dialog', { name: 'Cuentas para los accesos' }));

  // Muestra 1 sola tarjeta para el Conector y omite el ruido de Cuenta principal faltante
  expect(dialog.getAllByRole('radiogroup')).toHaveLength(1);
  expect(dialog.queryByText('La Identidad no tiene una Cuenta principal definida.')).toBeNull();
  expect(dialog.queryByText(/Conexión técnica:/)).toBeNull();
  expect(dialog.getByText('Banca Operativa')).toBeTruthy();
  expect(dialog.getByText('811-Workplace')).toBeTruthy();
  expect(dialog.getByText('AD Empresarial')).toBeTruthy();

  // Stepper progresivo visible con Paso 1
  expect(dialog.getByRole('navigation', { name: 'Progreso de la operación' })).toBeTruthy();

  await user.click(dialog.getByRole('radio', { name: /Crear cuenta nueva/ }));
  fireEvent.change(dialog.getByRole('textbox', { name: /Nombre de usuario/ }), { target: { value: 'atest3' } });
  fireEvent.change(dialog.getByRole('textbox', { name: 'Dominio / ámbito' }), { target: { value: 'NOVA' } });
  await user.click(dialog.getByRole('switch', { name: /Definir como Cuenta principal/ }));
  fireEvent.change(dialog.getByRole('textbox', { name: /^Motivo/ }), { target: { value: 'Alta inicial AD' } });

  expect(dialog.getByText('NOVA\\atest3')).toBeTruthy();
  await user.click(dialog.getByRole('button', { name: 'Continuar' }));

  expect(completed).toHaveBeenCalledExactlyOnceWith(rows.map((row) => ({
    applicationId: row.applicationId,
    connectorId: 'ad-nova',
    isReturn: false,
    previewVersion: row.previewVersion,
    mode: 'Manual',
    manualAccount: {
      username: 'atest3',
      domain: 'NOVA',
      notes: null,
      isPrivileged: false,
      isMainAccount: true,
      reason: 'Alta inicial AD',
    },
  })));
  client.clear();
});
