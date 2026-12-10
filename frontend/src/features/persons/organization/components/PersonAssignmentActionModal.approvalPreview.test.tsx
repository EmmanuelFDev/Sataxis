// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { afterEach, expect, it, vi } from 'vitest';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { previewManualReturnApproval, previewMovementApproval } from '@/features/persons/api/identityGovernanceRepository';
import type { PersonOrganizationalAssignment } from '../domain/personOrganization.types';
import { PersonAssignmentActionModal } from './PersonAssignmentActionModal';
import { FormalLogicalAccountReview } from './FormalLogicalAccountReview';
import { formalAssignmentConfirmation } from '../domain/formalAssignmentConfirmation';
import type { LogicalAccountRequirementPreview } from '@/shared/governed-operations/approvalPreview';
import type { OperationReasonMode } from '@/features/access-approval-policy/domain/accessApprovalPolicyTypes';

const policy = vi.hoisted((): { requiredApprovalCount: number; operationReasonMode: OperationReasonMode } =>
  ({ requiredApprovalCount: 2, operationReasonMode: 'Optional' }));

vi.mock('@/features/access-approval-policy/hooks/useActionExecutionPolicy', () => ({
  useActionExecutionPolicy: () => ({ isReady: true, requiredApprovalCount: policy.requiredApprovalCount,
    operationReasonMode: policy.operationReasonMode, operationReasonRequiredByApproval: policy.requiredApprovalCount > 0 }),
}));
vi.mock('@/features/persons/api/identityGovernanceRepository', () => ({ previewManualReturnApproval: vi.fn(), previewMovementApproval: vi.fn() }));
vi.mock('@/features/organization-units', () => ({
  OrganizationUnitSelect: ({ onChange }: { onChange: (id: string) => void }) =>
    <button type="button" onClick={() => onChange('north')}>Elegir Norte</button>,
}));
vi.mock('@/features/positions', () => ({
  PositionSelect: ({ onChange }: { onChange: (id: string, option: { organizationUnitPositionId: string }) => void }) =>
    <button type="button" onClick={() => onChange('cashier', { organizationUnitPositionId: 'north-cashier' })}>Elegir Cajero</button>,
}));

afterEach(() => {
  cleanup(); vi.clearAllMocks();
  policy.requiredApprovalCount = 2; policy.operationReasonMode = 'Optional';
});

it.each([
  { kind: 'return', title: 'Volver a Centro / Cajero' },
  { kind: 'move', title: 'Mover Posición primaria' },
  { kind: 'close', title: 'Finalizar asignación' },
  { kind: 'make-primary', title: 'Hacer principal' },
  { kind: 'cancel', title: 'Cancelar asignación futura' },
] as const)('explica $kind sin Motivo, aprobaciones ni Cuentas pendientes y conserva el borrador al volver', async ({ kind, title }) => {
  policy.requiredApprovalCount = 0; policy.operationReasonMode = 'Hidden';
  vi.mocked(previewManualReturnApproval).mockResolvedValue({ flows: [], logicalAccountRequirements: [] });
  vi.mocked(previewMovementApproval).mockResolvedValue({ flows: [], logicalAccountRequirements: [] });
  const onExecute = vi.fn().mockResolvedValue(false);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<QueryClientProvider client={client}>
    <PersonAssignmentActionModal isOpen actionKind={kind} deleteMode="Governed"
      assignment={{
        id: 'assignment', rowVersion: 'asignacion', organizationUnitPositionId: 'central-cashier', organizationUnitId: 'central',
        organizationUnitName: 'Centro', positionId: 'cashier', positionName: 'Cajero', isPrimary: true, isHistorical: false,
        validFrom: kind === 'cancel' ? '2030-10-30T12:00:00Z' : '2020-10-30T12:00:00Z',
        normalizedStatus: kind === 'cancel' ? 'Scheduled' : 'Current', statusLabel: 'Asignación', governedOperations: [],
      }}
      movement={kind === 'return' ? {
        id: 'movement', rowVersion: 'movimiento', sourceAssignmentId: 'source', targetAssignmentId: 'assignment',
        sourceName: 'Centro / Cajero', targetName: 'Norte / Cajero', startAt: '2020-10-30T12:00:00Z',
        returnAssignmentId: null, returnAt: null, canCancel: false, canCompensate: true,
        cancelledAt: null, compensatedAt: null, hasReturned: false, taskId: 'task',
      } : undefined}
      onClose={vi.fn()} onExecute={onExecute} />
    <SataxisDialogHost />
  </QueryClientProvider>);
  const user = userEvent.setup();
  const form = within(screen.getByRole('dialog', { name: title }));
  if (kind === 'move') {
    await user.click(form.getByRole('button', { name: 'Elegir Norte' }));
    await user.click(form.getByRole('button', { name: 'Elegir Cajero' }));
  }
  const saveLabel = kind === 'cancel' ? 'Cancelar asignación' : 'Guardar';
  await user.click(form.getByRole('button', { name: saveLabel }));
  await waitFor(() => expect(screen.getAllByRole('dialog', { name: title })).toHaveLength(2));
  let confirmation = within(screen.getByRole('button', { name: 'Volver' }).closest('[role="dialog"]')!);
  const summary = confirmation.getByText(/^Se solicitará/);
  if (kind === 'return') {
    expect(summary.textContent).toContain('Centro / Cajero');
    expect(summary.textContent).toContain('cuando se aplique la operación');
    expect(summary.textContent).toContain('Se conservará el período trabajado');
  }
  expect(confirmation.queryByRole('textbox', { name: /Motivo/ })).toBeNull();
  expect(onExecute).not.toHaveBeenCalled();
  await user.click(confirmation.getByRole('button', { name: 'Volver' }));
  await waitFor(() => expect(screen.getAllByRole('dialog', { name: title })).toHaveLength(1));
  await user.click(form.getByRole('button', { name: saveLabel }));
  await waitFor(() => expect(screen.getAllByRole('dialog', { name: title })).toHaveLength(2));
  confirmation = within(screen.getByRole('button', { name: 'Volver' }).closest('[role="dialog"]')!);
  await user.click(confirmation.getByRole('button', { name: saveLabel }));
  await waitFor(() => expect(onExecute).toHaveBeenCalledExactlyOnceWith(expect.objectContaining({
    kind, assignmentId: 'assignment', rowVersion: kind === 'return' ? 'movimiento' : 'asignacion', reason: '',
    targetPairId: kind === 'move' ? 'north-cashier' : undefined,
    effectiveAtIso: kind === 'return' || kind === 'move' || kind === 'cancel' ? undefined : expect.any(String),
  })));
  await waitFor(() => expect(form.getByRole('button', { name: saveLabel })).toHaveProperty('disabled', false));
  expect(screen.getAllByRole('dialog', { name: title })).toHaveLength(1);
  client.clear();
});

it.each(['move', 'return'] as const)('conserva sólo la confirmación normal de %s con ocho reutilizaciones automáticas', async kind => {
  policy.requiredApprovalCount = 0;
  policy.operationReasonMode = 'Hidden';
  const rows = Array.from({ length: 8 }, (_, index): LogicalAccountRequirementPreview => {
    const ad = index < 2;
    const accountId = ad ? 'account-ad' : 'account-sql';
    return { applicationId: `app-${index}`, applicationName: `Aplicación ${index}`, connectorId: ad ? 'ad' : 'sql',
      connectorName: ad ? 'Directorio' : 'SQL', technicalConnectionId: ad ? 'connection-ad' : 'connection-sql',
      technicalConnectionName: ad ? 'Conexión AD' : 'Conexión SQL',
      effectiveAt: '2030-01-01T12:00:00Z', isReturn: kind === 'return', status: 'ReusableAccount',
      proposedName: 'ana', nameIssue: null, previewVersion: `version-${index}`, reusableAccountId: accountId,
      automaticExistingLink: true, candidates: [{ accountId, username: 'ana', domain: ad ? 'BANCO' : null, canLinkAutomatically: true }] };
  });
  vi.mocked(previewMovementApproval).mockResolvedValue({ flows: [], logicalAccountRequirements: rows });
  vi.mocked(previewManualReturnApproval).mockResolvedValue({ flows: [], logicalAccountRequirements: rows });
  const onExecute = vi.fn().mockResolvedValue(false);
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const title = kind === 'move' ? 'Mover Posición primaria' : 'Volver a Centro / Cajero';
  render(<QueryClientProvider client={client}>
    <PersonAssignmentActionModal isOpen actionKind={kind} deleteMode="Governed" onClose={vi.fn()} onExecute={onExecute}
      assignment={{ id: 'assignment', rowVersion: 'assignment-version', organizationUnitPositionId: 'central-cashier',
        organizationUnitId: 'central', organizationUnitName: 'Centro', positionId: 'cashier', positionName: 'Cajero',
        isPrimary: true, validFrom: '2020-01-01T12:00:00Z', normalizedStatus: 'Current', statusLabel: 'Vigente',
        isHistorical: false, governedOperations: [] }}
      movement={kind === 'return' ? { id: 'movement', rowVersion: 'movement-version', sourceAssignmentId: 'source',
        targetAssignmentId: 'assignment', sourceName: 'Centro / Cajero', targetName: 'Norte / Cajero',
        startAt: '2020-01-01T12:00:00Z', returnAssignmentId: null, returnAt: null, canCancel: false,
        canCompensate: true, cancelledAt: null, compensatedAt: null, hasReturned: false, taskId: 'task' } : undefined} />
    <SataxisDialogHost />
  </QueryClientProvider>);
  const user = userEvent.setup();
  const form = within(screen.getByRole('dialog', { name: title }));
  if (kind === 'move') {
    await user.click(form.getByRole('button', { name: 'Elegir Norte' }));
    await user.click(form.getByRole('button', { name: 'Elegir Cajero' }));
  }
  await user.click(form.getByRole('button', { name: 'Guardar' }));
  const confirmation = within((await screen.findByRole('button', { name: 'Volver' })).closest('[role="dialog"]')!);
  expect(screen.queryByRole('dialog', { name: 'Cuentas receptoras' })).toBeNull();
  expect(confirmation.getByText(/^Se solicitará/).textContent).not.toContain('Resolución de Cuentas receptoras');
  expect(confirmation.queryByText(/Aplicación 0/)).toBeNull();
  expect(confirmation.queryByRole('textbox', { name: /Motivo/ })).toBeNull();
  expect(onExecute).not.toHaveBeenCalled();
  await user.click(confirmation.getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(onExecute).toHaveBeenCalledExactlyOnceWith(expect.objectContaining({
    kind, rowVersion: kind === 'move' ? 'assignment-version' : 'movement-version',
    logicalAccountDecisions: rows.map(row => ({ applicationId: row.applicationId, connectorId: row.connectorId,
      isReturn: row.isReturn, previewVersion: row.previewVersion, mode: 'Reuse',
      existingAccountId: row.connectorId === 'ad' ? 'account-ad' : 'account-sql' })),
  })));
  client.clear();
});

it('revisa la Cuenta de la Posición original antes de enviar Volver ahora', async () => {
  policy.requiredApprovalCount = 0;
  const user = userEvent.setup();
  const onExecute = vi.fn().mockResolvedValue(true);
  vi.mocked(previewManualReturnApproval).mockResolvedValue({ flows: [], logicalAccountRequirements: [{
    applicationId: 'origin', applicationName: 'Origen', connectorId: 'test', connectorName: 'Conector de prueba',
    effectiveAt: '2026-10-01T12:00:00Z', isReturn: true, status: 'MissingAccount',
    proposedName: 'cuenta-origen', nameIssue: null, previewVersion: 'version-vuelta',
  }] });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const view = (rowVersion: string) => <QueryClientProvider client={client}>
    <PersonAssignmentActionModal isOpen actionKind="return" deleteMode="Governed"
      assignment={{
        id: 'assignment', rowVersion: 'asignacion', organizationUnitPositionId: 'north-cashier', organizationUnitId: 'north',
        organizationUnitName: 'Norte', positionId: 'cashier', positionName: 'Cajero', isPrimary: true, isHistorical: false,
        validFrom: '2020-10-30T12:00:00Z', normalizedStatus: 'Current', statusLabel: 'Vigente', governedOperations: [],
      }}
      movement={{
        id: 'movement', rowVersion, sourceAssignmentId: 'source', targetAssignmentId: 'assignment',
        sourceName: 'Centro / Cajero', targetName: 'Norte / Cajero', startAt: '2020-10-30T12:00:00Z',
        returnAssignmentId: null, returnAt: null, canCancel: false, canCompensate: true,
        cancelledAt: null, compensatedAt: null, hasReturned: false, taskId: 'task',
      }}
      onClose={vi.fn()} onExecute={onExecute} />
    <SataxisDialogHost />
  </QueryClientProvider>;
  const { rerender } = render(view('movimiento'));
  rerender(view('refresco-del-servidor'));
  fireEvent.click(within(screen.getByRole('dialog', { name: 'Volver a Centro / Cajero' })).getByRole('button', { name: 'Guardar' }));
  await screen.findByRole('dialog', { name: 'Cuentas para los accesos' });
  const reviewDialog = () => screen.getByRole('dialog', { name: 'Cuentas para los accesos' });
  await waitFor(() => expect(reviewDialog().parentElement?.parentElement).toBe(document.body));
  await user.click(within(reviewDialog()).getByRole('radio', { name: /Crear cuenta-origen/ }));
  fireEvent.click(within(reviewDialog()).getByRole('button', { name: 'Continuar' }));
  const confirmation = within((await screen.findByRole('textbox', { name: 'Motivo (opcional)' })).closest('[role="dialog"]')!);
  expect(confirmation.getByText('Conector de prueba')).toBeTruthy();
  expect(confirmation.getByText('Crear automáticamente')).toBeTruthy();
  expect(confirmation.getByText('cuenta-origen')).toBeTruthy();
  expect(confirmation.getByText('Origen')).toBeTruthy();
  fireEvent.click(confirmation.getByRole('button', { name: 'Guardar' }));

  expect(previewManualReturnApproval).toHaveBeenCalledWith('movement', { rowVersion: 'movimiento', reason: '', effectiveAt: undefined });
  await waitFor(() => expect(onExecute).toHaveBeenCalledWith(expect.objectContaining({
    kind: 'return', rowVersion: 'movimiento', effectiveAtIso: undefined, logicalAccountDecisions: [{
      applicationId: 'origin', connectorId: 'test', isReturn: true, previewVersion: 'version-vuelta', mode: 'Automatic',
    }],
  })));
});

it.each([0, 2])('muestra las Cuentas faltantes con %i aprobaciones y conserva el destino al volver', async requiredApprovalCount => {
  policy.requiredApprovalCount = requiredApprovalCount;
  const user = userEvent.setup();
  const onExecute = vi.fn().mockResolvedValue(true);
  const assignment: PersonOrganizationalAssignment = {
    id: 'assignment', rowVersion: 'actual', organizationUnitPositionId: 'central-cashier',
    organizationUnitId: 'central', organizationUnitName: 'Centro', positionId: 'cashier', positionName: 'Cajero',
    isPrimary: true, validFrom: '2020-10-30T12:00:00.000Z', normalizedStatus: 'Current', statusLabel: 'Vigente',
    isHistorical: false, governedOperations: [],
  };
  vi.mocked(previewMovementApproval).mockResolvedValue({
    logicalAccountRequirements: [{
      applicationId: 'creditos', applicationName: 'Créditos', connectorId: 'test',
      connectorName: 'Conector de prueba', effectiveAt: '2030-01-01T00:00:00Z', isReturn: false,
      status: 'MissingAccount', proposedName: '000143', nameIssue: null, previewVersion: 'version-inicio',
    }],
    flows: requiredApprovalCount === 0 ? [] : [{
    operation: 'Trasladar Unidad/Posición', policy: 'Aprobar traslados',
    configuredLevelCount: 2, requiredDecisionCount: 2, allowMultipleFunctions: false, issue: null,
    assignees: [
      { level: 1, label: 'Responsable de la Unidad de origen · Centro', username: 'ana', personName: 'Ana Vera', group: null },
      { level: 2, label: 'Responsable de la Unidad de destino · Norte', username: 'mario', personName: 'Mario Díaz', group: null },
    ],
  }] });
  render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
    <PersonAssignmentActionModal isOpen actionKind="move" deleteMode="Governed" assignment={assignment}
      onClose={vi.fn()} onExecute={onExecute} />
    <SataxisDialogHost />
  </QueryClientProvider>);
  const form = () => within(screen.getByRole('dialog', { name: 'Mover Posición primaria' }));
  fireEvent.click(form().getByRole('button', { name: 'Elegir Norte' }));
  fireEvent.click(form().getByRole('button', { name: 'Elegir Cajero' }));
  fireEvent.click(form().getByRole('button', { name: 'Guardar' }));
  await screen.findByRole('dialog', { name: 'Cuentas para los accesos' });
  const reviewDialog = () => screen.getByRole('dialog', { name: 'Cuentas para los accesos' });
  const review = () => within(reviewDialog());
  await waitFor(() => expect(reviewDialog().parentElement?.parentElement).toBe(document.body));
  const resolution = 'Resolución de Créditos / Conector de prueba';
  const radioGroup = () => within(review().getByRole('radiogroup', { name: resolution }));
  expect(review().getByRole('button', { name: 'Continuar' })).toHaveProperty('disabled', true);
  await user.click(radioGroup().getByRole('radio', { name: /Crear 000143/ }));
  expect(radioGroup().getByRole('radio', { name: /Crear 000143/ }).getAttribute('aria-checked')).toBe('true');
  expect(review().getByRole('button', { name: 'Continuar' })).toHaveProperty('disabled', false);
  await user.click(review().getByRole('button', { name: 'Volver' }));
  const discard = within(await screen.findByRole('dialog', { name: /descartar|cambios sin guardar/i }));
  fireEvent.click(discard.getByRole('button', { name: 'Seguir editando' }));
  expect(radioGroup().getByRole('radio', { name: /Crear 000143/ }).getAttribute('aria-checked')).toBe('true');

  await user.click(review().getByRole('button', { name: 'Volver' }));
  const discardAgain = within(await screen.findByRole('dialog', { name: 'Cambios sin guardar' }));
  fireEvent.click(discardAgain.getByRole('button', { name: 'Descartar' }));
  await waitFor(() => expect(screen.queryByRole('dialog', { name: 'Cuentas para los accesos' })).toBeNull());
  expect(onExecute).not.toHaveBeenCalled();
  await user.click(form().getByRole('button', { name: 'Guardar' }));
  await screen.findByRole('dialog', { name: 'Cuentas para los accesos' });
  await waitFor(() => expect(reviewDialog().parentElement?.parentElement).toBe(document.body));
  expect(radioGroup().getByRole('radio', { name: /Crear 000143/ }).getAttribute('aria-checked')).toBe('false');
  await user.click(radioGroup().getByRole('radio', { name: /Crear 000143/ }));
  fireEvent.click(review().getByRole('button', { name: 'Continuar' }));
  let confirmation = within((await screen.findByRole('textbox', { name: 'Motivo (opcional)' })).closest('[role="dialog"]')!);
  expect(confirmation.getByText('Conector de prueba')).toBeTruthy();
  expect(confirmation.getByText('Crear automáticamente')).toBeTruthy();
  expect(confirmation.getByText('000143')).toBeTruthy();
  expect(confirmation.getByText('Créditos')).toBeTruthy();
  if (requiredApprovalCount > 0) {
    expect(confirmation.getByText(/ana \(Ana Vera\)/)).toBeTruthy();
    expect(confirmation.getByText(/mario \(Mario Díaz\)/)).toBeTruthy();
  }
  fireEvent.click(confirmation.getByRole('button', { name: 'Volver' }));
  await waitFor(() => expect(screen.queryByRole('textbox', { name: 'Motivo (opcional)' })).toBeNull());
  expect(onExecute).not.toHaveBeenCalled();
  fireEvent.click(form().getByRole('button', { name: 'Guardar' }));
  await screen.findByRole('dialog', { name: 'Cuentas para los accesos' });
  expect(radioGroup().getByRole('radio', { name: /Crear 000143/ }).getAttribute('aria-checked')).toBe('true');
  fireEvent.click(review().getByRole('button', { name: 'Continuar' }));
  confirmation = within((await screen.findByRole('textbox', { name: 'Motivo (opcional)' })).closest('[role="dialog"]')!);
  fireEvent.click(confirmation.getByRole('button', { name: 'Guardar' }));
  await waitFor(() => expect(onExecute).toHaveBeenCalledWith(expect.objectContaining({
    kind: 'move', assignmentId: 'assignment', targetPairId: 'north-cashier', rowVersion: 'actual',
    logicalAccountDecisions: [{ applicationId: 'creditos', connectorId: 'test', isReturn: false,
      previewVersion: 'version-inicio', mode: 'Automatic' }],
  })));
  expect(previewMovementApproval).toHaveBeenCalledTimes(3);
  expect(previewMovementApproval).toHaveBeenCalledWith('assignment', expect.objectContaining({
    organizationUnitPositionId: 'north-cashier', rowVersion: 'actual', isTemporary: false,
  }));
});

it('permite alta manual inline sin abrir otro modal y devuelve el borrador tipado al continuar', async () => {
  const user = userEvent.setup();
  const complete = vi.fn();
  policy.requiredApprovalCount = 0;
  const rows: LogicalAccountRequirementPreview[] = [
    { applicationId: 'ventas', applicationName: 'Ventas', connectorId: 'sql', connectorName: 'SQL',
      effectiveAt: '2031-01-01T00:00:00Z', isReturn: false, status: 'ReusableAccount', proposedName: 'ct_ventas',
      nameIssue: null, previewVersion: 'candidato', reusableAccountId: 'cuenta-existente', technicalConnectionName: 'Conexión Ventas', candidates: [{ accountId: 'cuenta-existente', username: 'ct_ventas', domain: null, canLinkAutomatically: true }] },
    { applicationId: 'compras', applicationName: 'Compras', connectorId: 'odbc', connectorName: 'ODBC',
      effectiveAt: '2031-01-02T00:00:00Z', isReturn: true, status: 'MissingAccount', proposedName: null,
      nameIssue: 'La regla no produce un nombre literal.', previewVersion: 'borrador' },
  ];
  render(<>
    <FormalLogicalAccountReview rows={rows} previous={[]} complete={complete} />
    <SataxisDialogHost />
  </>);
  const review = () => within(screen.getByRole('dialog', { name: 'Cuentas para los accesos' }));
  await waitFor(() => expect(screen.getByRole('dialog', { name: 'Cuentas para los accesos' }).parentElement?.parentElement).toBe(document.body));
  expect(review().getAllByText('ct_ventas').length).toBeGreaterThan(0);
  expect(review().getByText(/Conexión Ventas/)).toBeTruthy();

  const firstGroup = within(review().getByRole('radiogroup', { name: 'Resolución de Ventas / SQL' }));
  const secondGroup = within(review().getByRole('radiogroup', { name: 'Resolución de Retorno · Compras / ODBC' }));
  await user.click(firstGroup.getByRole('radio', { name: /Usar cuenta existente/ }));
  await user.click(secondGroup.getByRole('radio', { name: /Crear cuenta nueva/ }));
  expect(screen.queryByRole('dialog', { name: 'Definir Cuenta manual' })).toBeNull();

  const manualSection = within(review().getByRole('region', { name: 'Retorno · Compras / ODBC' }));
  await user.type(manualSection.getByRole('textbox', { name: /Nombre de usuario/ }), 'cuenta_elegida');
  await user.type(manualSection.getByRole('textbox', { name: 'Dominio / ámbito' }), 'Compras');
  await user.type(manualSection.getByRole('textbox', { name: 'Motivo (opcional)' }), 'Alta en destino');
  expect(complete).not.toHaveBeenCalled();
  expect(review().getByText('Compras\\cuenta_elegida')).toBeTruthy();
  await user.click(review().getByRole('button', { name: 'Continuar' }));
  expect(complete).toHaveBeenCalledWith([
    { applicationId: 'ventas', connectorId: 'sql', isReturn: false, previewVersion: 'candidato', mode: 'Reuse', existingAccountId: 'cuenta-existente' },
    { applicationId: 'compras', connectorId: 'odbc', isReturn: true, previewVersion: 'borrador', mode: 'Manual',
      manualAccount: { username: 'cuenta_elegida', domain: 'Compras', notes: null, isPrivileged: false,
        isMainAccount: false, reason: 'Alta en destino' } },
  ]);
  const confirmation = formalAssignmentConfirmation({ logicalAccountRequirements: rows, flows: [] },
    '¿Guardar el traslado?', complete.mock.calls[0][0]);
  expect(confirmation).toContain('Reutilizar Cuenta existente: ct_ventas');
  expect(confirmation).toContain('Crear Cuenta manualmente: cuenta_elegida');
}, 15_000);
