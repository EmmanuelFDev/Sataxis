// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { EntityOperationContext } from '@/shared/governed-operations/EntityOperationContext';
import type { GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import {
  GovernedOperationStatusPill,
  governedOperationCompactStatusLabel,
  governedOperationStatusLabel,
  governedOperationStatusTooltip,
} from './GovernedOperationStatusPill';
import { translateGovernedOperationWaitingReason } from '@/shared/governed-operations/governedOperationWaitingReasonPresentation';
import { SelectorItemRow } from '@/shared/ui/ItemListSelector/SelectorItemRow';

afterEach(cleanup);

const operation: GovernedOperationSummary = {
  taskId: '11111111-1111-4111-8111-111111111111',
  entityType: 'CostCenter',
  entityId: '22222222-2222-4222-8222-222222222222',
  operationType: 'RotateCredentials',
  operationLabel: 'Cambio de credenciales',
  canManageFromContext: true,
  operationalRecovery: null,
  jobType: 'ModelChange',
  status: 'PendingApproval',
  presentationState: 'PendingApproval',
  summary: 'Cambio pendiente',
  entitySequence: 1,
  predecessorTaskId: null,
  waitingReason: '',
  requestedAt: '2026-11-03T12:00:00Z',
  availableAt: '2026-11-03T12:00:00Z',
  startedAt: null,
  finishedAt: null,
  isPending: true,
  isTerminal: false,
  applied: false,
  effectiveState: 'PendingApproval',
  errorMessage: '',
  workerDispatch: {
    group: 'ModelChange',
    mode: 'Automatic',
    status: 'PendingApproval',
    blockReason: 'La tarea espera completar las aprobaciones requeridas.',
    policy: 'Approval',
    approvalCount: 0,
    requiredApprovalCount: 1,
    decidedAt: null,
    canRetry: false,
  },
  childSummary: { total: 0, active: 0, failed: 0, completed: 0, cancelled: 0, rejected: 0, verificationPending: 0 },
};

it('muestra una etiqueta compacta en una línea y conserva la descripción completa', async () => {
  render(<MemoryRouter><GovernedOperationStatusPill operation={operation} /></MemoryRouter>);

  const compactLabel = screen.getByText('Cambio de credenciales por aprobar');
  expect(compactLabel).toBeTruthy();
  expect(screen.queryByText('Cambio de credenciales pendiente de aprobación')).toBeNull();
  expect(screen.getByRole('link', {
    name: 'Cambio de credenciales pendiente de aprobación. Ir a tarea gobernada',
  })).toBeTruthy();
  fireEvent.pointerEnter(compactLabel);
  expect((await screen.findByRole('tooltip')).textContent)
    .toContain('Cambio de credenciales. Falta 1 aprobación.');
  expect(governedOperationStatusLabel(operation)).toBe('Cambio de credenciales pendiente de aprobación');
});

it('completa en el tooltip el conteo truncable de trabajos derivados fallidos', () => {
  const failed = {
    ...operation,
    operationType: 'Deactivate',
    operationLabel: 'Desactivar Aplicación',
    actionLabel: 'Desactivación',
    presentationState: 'RequiresAttention' as const,
    applied: true,
    childSummary: { ...operation.childSummary, total: 10, failed: 10 },
  };

  expect(governedOperationStatusTooltip(failed)).toBe(
    'Desactivar Aplicación · Aplicado con errores derivados · 10 trabajos derivados con error',
  );
});

it.each([{ disabled: true }, { readOnly: true }])(
  'permite consultar la tarea de una fila inactiva sin habilitar su selección: %j', rowState => {
    const open = vi.fn();
    const select = vi.fn();
    render(<MemoryRouter><EntityOperationContext.Provider value={{ open, menuTaskId: null }}>
      <SelectorItemRow item={{ id: 'assignment', name: 'Puesto de prueba',
        statusIndicator: <GovernedOperationStatusPill operation={operation} /> }}
        {...rowState} onClick={select} />
    </EntityOperationContext.Provider></MemoryRouter>);

    const row = screen.getByRole('option');
    fireEvent.click(row);
    expect(select).not.toHaveBeenCalled();
    const trigger = screen.getByRole('link', {
      name: 'Cambio de credenciales pendiente de aprobación. Ver acciones',
    });
    expect(trigger.closest('[aria-disabled]')?.getAttribute('aria-disabled')).toBe('false');
    fireEvent.click(trigger);
    expect(open).toHaveBeenCalledOnce();
    expect(open.mock.calls[0][0].operation).toBe(operation);
    expect(select).not.toHaveBeenCalled();
    expect(row.getAttribute('aria-disabled')).toBe('true');
  },
);

it('presenta el estado autoritativo en cola después de aprobar sin caer en el fallback pendiente', () => {
  const queued = { ...operation, presentationState: 'Queued' };
  expect(governedOperationCompactStatusLabel(queued)).toBe('Rotación en cola');
  expect(governedOperationStatusLabel(queued)).toBe('Cambio de credenciales en cola');

  render(<MemoryRouter><EntityOperationContext.Provider value={{ open: () => {}, menuTaskId: null }}>
    <GovernedOperationStatusPill operation={queued} />
  </EntityOperationContext.Provider></MemoryRouter>);
  const trigger = screen.getByRole('link', { name: 'Cambio de credenciales en cola. Ver acciones' });
  expect(trigger.querySelector('svg.animate-spin')).toBeTruthy();
  expect(trigger.querySelectorAll('svg')).toHaveLength(2);
});

it.each(['ManualReview', 'ManualReviewRequired'])(
  'muestra una revisión administrativa %s sin rotularla como concesión', operationType => {
    const review = { ...operation, operationType, operationLabel: 'Revisar acceso', actionLabel: 'Revisión',
      elementTypeLabel: 'Acceso', presentationState: 'AccessRequested', applied: false };
    const label = governedOperationStatusLabel(review);
    expect(label).toBe('Acceso - Revisión - Solicitada');
    render(<MemoryRouter><GovernedOperationStatusPill operation={review} /></MemoryRouter>);
    expect(screen.getByText('Acceso - Revisión')).toBeTruthy();
    expect(screen.queryByText(/Concesión/)).toBeNull();
  },
);

it.each(['PendingApproval', 'WaitingManual', 'Queued', 'Running', 'Paused'])(
  'conserva el elemento y ambas operaciones en la etiqueta compacta durante %s', presentationState => {
    const joint = { ...operation, presentationState, actionLabel: 'Desactivación y edición',
      elementTypeLabel: 'Identidad', elementLabel: 'Identidad de prueba' };
    const label = governedOperationStatusLabel(joint);
    expect(label).toContain('Identidad - Desactivación y edición - ');
    render(<MemoryRouter><GovernedOperationStatusPill operation={joint} /></MemoryRouter>);
    expect(screen.getByRole('link', { name: `${label}. Ir a tarea gobernada` })).toBeTruthy();
    const compactLabel = presentationState === 'PendingApproval'
      ? 'Identidad - Desactivación y edición por aprobar'
      : presentationState === 'Running'
        ? 'Identidad - Desactivación y edición en curso'
        : presentationState === 'Queued'
          ? 'Identidad - Desactivación y edición en cola'
        : 'Identidad - Desactivación y edición';
    expect(screen.getByText(compactLabel).parentElement?.textContent).toBe(compactLabel);
  },
);

it.each([
  ['PendingApproval', false, 'Pendiente de aprobación'],
  ['WaitingManual', false, 'Espera envío'],
  ['RequiresAttention', true, 'Aplicado con errores derivados'],
  ['PendingVerification', true, 'Verificación de accesos pendiente'],
])('separa operación y estado %s sin perder el detalle ni las acciones', async (presentationState, applied, statusLabel) => {
  const joint = { ...operation, presentationState, applied,
    elementTypeLabel: 'Posición principal', actionLabel: 'Traslado y edición',
    elementLabel: 'Posición principal de Identidad de prueba', canManageFromContext: false };
  render(<MemoryRouter><EntityOperationContext.Provider value={{ open: () => {}, menuTaskId: null }}>
    <GovernedOperationStatusPill operation={joint} />
  </EntityOperationContext.Provider></MemoryRouter>);

  const trigger = screen.getByRole('link', { name: `${governedOperationStatusLabel(joint)}. Ver estado` });
  const operationLabel = 'Traslado de posición principal';
  const visibleText = presentationState === 'RequiresAttention' ? `${operationLabel} · Error`
    : presentationState === 'PendingApproval' ? `${operationLabel} por aprobar` : operationLabel;
  const visibleLabel = screen.getByText(visibleText);
  expect(screen.queryByText(statusLabel)).toBeNull();
  expect(trigger.getAttribute('data-operation-trigger')).toBe(operation.taskId);
  fireEvent.pointerEnter(visibleLabel);
  expect((await screen.findByRole('tooltip')).textContent).toBe(governedOperationStatusTooltip(joint));
});

it('conserva la navegación del Worker en una tarea nativa con etiqueta compacta', () => {
  const worker = { ...operation, taskKind: 'WorkerTask' as const, jobType: 'ConnectorRead',
    operationType: 'Reconcile', presentationState: 'Queued', entitySequence: null };
  render(<MemoryRouter><GovernedOperationStatusPill operation={worker} /></MemoryRouter>);
  expect(screen.getByRole('link').getAttribute('href')).toBe('/worker-operations');
  expect(screen.getByText('Reconciliación en cola')).toBeTruthy();
});

it.each(['Move', 'MoveOrganizationalPosition'])(
  'identifica el traslado propio %s en el texto visible y accesible', operationType => {
    const movement = { ...operation, operationType, operationLabel: 'Mover Unidad Organizativa',
      presentationState: 'Queued' };
    render(<MemoryRouter><GovernedOperationStatusPill operation={movement} /></MemoryRouter>);
    expect(screen.getByText('Traslado en cola')).toBeTruthy();
    expect(screen.getByRole('link', { name: 'Traslado en cola. Ir a tarea gobernada' })
      .getAttribute('href')).toBe('/access-change-tasks');
    expect(screen.queryByText('Cambio en cola')).toBeNull();
  },
);

it.each(['Queued', 'AppliedWithChildren'])(
  'presenta la ejecución manual %s sin convertirla en reconciliación', presentationState => {
    const manual = { ...operation, entityType: 'ScheduledJob', operationType: 'RunManually',
      operationLabel: 'Ejecución manual · Proceso programado', presentationState,
      applied: presentationState === 'AppliedWithChildren',
      childSummary: { ...operation.childSummary, total: 1, active: 1 } };
    render(<MemoryRouter><GovernedOperationStatusPill operation={manual} /></MemoryRouter>);
    expect(screen.getByText(presentationState === 'Queued' ? 'En cola' : 'Ejecución en curso')).toBeTruthy();
    expect(screen.getByRole('link').getAttribute('href')).toBe('/access-change-tasks');
    expect(governedOperationStatusTooltip(manual)).not.toMatch(/reconciliación|conciliar/i);
    expect(screen.queryByText('Cambio en cola')).toBeNull();
  },
);

it('presenta una ejecución activa como estado operativo y no como tarea pendiente', () => {
  const running = {
    ...operation,
    entityType: 'ScheduledJob',
    operationType: 'RunManually',
    operationLabel: 'Ejecución manual · Proceso programado',
    presentationState: 'Running',
  };
  render(<MemoryRouter><GovernedOperationStatusPill operation={running} /></MemoryRouter>);
  expect(screen.getByText('En ejecución')).toBeTruthy();
  expect(screen.queryByText('Ejecución')).toBeNull();
});

it('explicita el estado de una acción específica en ejecución', () => {
  const running = {
    ...operation,
    operationType: 'Deactivate',
    operationLabel: 'Desactivar Aplicación',
    presentationState: 'Running',
  };
  render(<MemoryRouter><GovernedOperationStatusPill operation={running} /></MemoryRouter>);
  expect(screen.getByText('Desactivación en curso')).toBeTruthy();
});

it('explicita que la edición continúa mientras se ejecutan trabajos derivados', () => {
  const running = {
    ...operation,
    operationType: 'UpdateAttributes',
    operationLabel: 'Actualizar Puesto',
    presentationState: 'DerivedWorkRunning',
  };
  render(<MemoryRouter><GovernedOperationStatusPill operation={running} /></MemoryRouter>);
  expect(screen.getByText('Edición en curso')).toBeTruthy();
});

it('explicita que la edición espera en cola antes de iniciar el trabajo derivado', () => {
  const queued = {
    ...operation,
    operationType: 'UpdateAttributes',
    operationLabel: 'Actualizar Puesto',
    presentationState: 'Queued',
  };
  render(<MemoryRouter><GovernedOperationStatusPill operation={queued} /></MemoryRouter>);
  expect(screen.getByText('Edición en cola')).toBeTruthy();
});

it('explicita que el traslado espera en cola antes de iniciar el trabajo derivado', () => {
  const queued = {
    ...operation,
    operationType: 'Move',
    operationLabel: 'Mover Puesto',
    presentationState: 'Queued',
  };
  render(<MemoryRouter><GovernedOperationStatusPill operation={queued} /></MemoryRouter>);
  expect(screen.getByText('Traslado en cola')).toBeTruthy();
});

it('mantiene la acción en curso mientras programa los accesos derivados', () => {
  const scheduled = {
    ...operation,
    operationType: 'Move',
    operationLabel: 'Mover Puesto',
    actionLabel: 'Traslado',
    presentationState: 'OrganizationalAccessScheduled',
  };
  render(<MemoryRouter><EntityOperationContext.Provider value={{ open: () => {}, menuTaskId: null }}>
    <GovernedOperationStatusPill operation={scheduled} />
  </EntityOperationContext.Provider></MemoryRouter>);
  const trigger = screen.getByRole('link', { name: 'Traslado - Aplicación de accesos en espera. Ver acciones' });
  expect(screen.getByText('Traslado en curso')).toBeTruthy();
  expect(trigger.querySelector('svg.animate-spin')).toBeTruthy();
  expect(trigger.querySelectorAll('svg')).toHaveLength(2);
});

it.each([
  ['OrganizationalAccessScheduled', 'Cambio de posición: Responsable → Cajero en curso', 'Aplicación de accesos en espera'],
  ['OrganizationalAccessRunning', 'Cambio de posición: Responsable → Cajero en curso', 'Aplicando accesos'],
  ['OrganizationalAccessRetry', 'Cambio de posición: Responsable → Cajero en reintento', 'Reintentando aplicación de accesos'],
  ['OrganizationalAccessFailed', 'Cambio de posición: Responsable → Cajero · Error', 'Error al aplicar accesos'],
] as const)('explica la asignación principal en %s sin repetir el estado anterior', async (
  presentationState,
  visibleLabel,
  tooltipState,
) => {
  const primaryAssignment = {
    ...operation,
    entityType: 'PersonOrganizationalAssignment',
    operationType: 'UpdateAttributes',
    operationLabel: 'Modificar Asignación organizativa',
    actionLabel: 'Asignación principal',
    elementTypeLabel: 'Posición',
    elementLabel: 'Cambio de posición: Responsable (Unidad Casa Central) → Cajero (Unidad Sucursal 1)',
    compactElementLabel: 'Cajero',
    transitionLabel: 'Responsable → Cajero',
    presentationState,
  };
  render(<MemoryRouter><EntityOperationContext.Provider value={{ open: () => {}, menuTaskId: null }}>
    <GovernedOperationStatusPill operation={primaryAssignment} />
  </EntityOperationContext.Provider></MemoryRouter>);

  const pill = screen.getByText(visibleLabel);
  expect(screen.queryByText(/Posición secundaria/i)).toBeNull();
  fireEvent.pointerEnter(pill);
  expect((await screen.findByRole('tooltip')).textContent)
    .toBe(`Cambio de posición: Responsable (Unidad Casa Central) → Cajero (Unidad Sucursal 1) · Asignación principal · ${tooltipState}`);
});

it.each([
  ['Queued', 'Finalización de posición: Cajero en cola'],
  ['Running', 'Finalización de posición: Cajero en curso'],
  ['Retry', 'Finalización de posición: Cajero en reintento'],
  ['Failed', 'Finalización de posición: Cajero · Error'],
] as const)('identifica la posición que finaliza en %s', (presentationState, visibleLabel) => {
  const closure = {
    ...operation,
    entityType: 'PersonOrganizationalAssignment',
    operationType: 'RemoveRelation',
    operationLabel: 'Finalizar asignación organizativa',
    actionLabel: 'Retiro',
    elementTypeLabel: 'Posición',
    elementLabel: 'Posición Cajero (Unidad Sucursal 1)',
    compactElementLabel: 'Cajero',
    presentationState,
  };
  render(<MemoryRouter><GovernedOperationStatusPill operation={closure} /></MemoryRouter>);
  expect(screen.getByText(visibleLabel)).toBeTruthy();
  expect(screen.getByRole('link', { name: `${governedOperationStatusLabel(closure)}. Ir a tarea gobernada` })).toBeTruthy();
});

it.each([
  ['Asignación principal', 'Cambio de posición: Responsable → Cajero en cola'],
  ['Traslado y edición', 'Traslado de posición: Responsable → Cajero en cola'],
  ['Asignación', 'Asignación de posición: Cajero en cola'],
  ['Retiro', 'Finalización de posición: Cajero en cola'],
  ['Vencimiento', 'Vencimiento de posición: Cajero en cola'],
  ['Traslado', 'Traslado de posición: Responsable → Cajero en cola'],
  ['Vuelta', 'Vuelta de posición: Responsable → Cajero en cola'],
  ['Cancelación', 'Cancelación del cambio de posición: Cajero en cola'],
  ['Cancelación del traslado', 'Cancelación del traslado: Cajero en cola'],
  ['Cancelación de la vuelta', 'Cancelación de la vuelta: Cajero en cola'],
  ['Cancelación del retiro', 'Cancelación de la finalización: Cajero en cola'],
  ['Cancelación de la asignación', 'Cancelación de la asignación: Cajero en cola'],
] as const)('describe la operación organizativa %s con lenguaje funcional', (actionLabel, visibleLabel) => {
  const organizationalOperation = {
    ...operation,
    entityType: 'PersonOrganizationalAssignment',
    operationType: 'UpdateAttributes',
    actionLabel,
    elementTypeLabel: 'Posición principal',
    elementLabel: 'Posición Cajero (Unidad Sucursal 1)',
    compactElementLabel: 'Cajero',
    transitionLabel: 'Responsable → Cajero',
    presentationState: 'Queued',
  };
  render(<MemoryRouter><GovernedOperationStatusPill operation={organizationalOperation} /></MemoryRouter>);
  expect(screen.getByText(visibleLabel)).toBeTruthy();
});

it.each([
  ['Creación', 'Asignación de posición principal en cola'],
  ['Traslado y edición', 'Traslado de posición principal en cola'],
  ['Retiro', 'Finalización de posición principal en cola'],
  ['Cancelación', 'Cancelación del cambio de posición principal en cola'],
  ['Cancelación del retiro', 'Cancelación de la finalización de posición principal en cola'],
] as const)('evita la etiqueta ambigua Posición principal - %s en proyecciones relacionadas', (actionLabel, visibleLabel) => {
  const relatedPosition = {
    ...operation,
    entityType: 'Person',
    operationType: 'UpdateAttributes',
    actionLabel,
    elementTypeLabel: 'Posición principal',
    elementLabel: 'Posición principal Cajero (Unidad Sucursal 1)',
    presentationState: 'Queued',
  };
  render(<MemoryRouter><GovernedOperationStatusPill operation={relatedPosition} /></MemoryRouter>);
  expect(screen.getByText(visibleLabel)).toBeTruthy();
  expect(screen.queryByText(new RegExp(`Posición principal - ${actionLabel}`, 'i'))).toBeNull();
});

it('mantiene la edición en curso cuando el cambio principal terminó pero quedan trabajos derivados activos', () => {
  const running = {
    ...operation,
    operationType: 'UpdateAttributes',
    operationLabel: 'Actualizar Puesto',
    presentationState: 'AppliedWithChildren',
    applied: true,
    childSummary: {
      total: 1,
      active: 1,
      failed: 0,
      completed: 0,
      cancelled: 0,
      rejected: 0,
      verificationPending: 0,
    },
  };
  render(<MemoryRouter><GovernedOperationStatusPill operation={running} /></MemoryRouter>);
  expect(screen.getByText('Edición en curso')).toBeTruthy();
});

it('conserva el contexto de la ejecución relacionada sin repetir la operación', () => {
  const related = { ...operation, entityType: 'ScheduledJob', operationType: 'RunManually',
    operationLabel: 'Ejecución manual · Proceso programado', elementTypeLabel: 'Proceso',
    presentationState: 'AppliedWithChildren', applied: true,
    childSummary: { ...operation.childSummary, total: 1, active: 1 } };
  expect(governedOperationStatusLabel(related)).toBe('Proceso - Ejecución - Pendiente de finalizar');
});

it('conserva los errores y el vocabulario de reconciliación de las otras operaciones', () => {
  const manual = { ...operation, entityType: 'ScheduledJob', operationType: 'RunManually',
    presentationState: 'AppliedWithChildren', applied: true,
    childSummary: { ...operation.childSummary, total: 1, failed: 1 } };
  expect(governedOperationCompactStatusLabel(manual)).toBe('Aplicado con errores');
  expect(governedOperationCompactStatusLabel({ ...operation, operationType: 'Reconcile',
    presentationState: 'AppliedWithChildren' })).toBe('Pendiente de conciliar');
});

it('presenta en español la recuperación operativa y no expone su código interno', async () => {
  const recovered: GovernedOperationSummary = {
    ...operation,
    operationType: 'Deactivate',
    operationLabel: 'Desactivar Persona',
    presentationState: 'RequiresAttention',
    summary: 'OperabilityRecovered',
    waitingReason: 'OperabilityRecovered',
    operationalRecovery: {
      version: 1,
      executionQueueItemId: operation.taskId,
      recoveredBySysUserId: '33333333-3333-4333-8333-333333333333',
      recoveredAt: '2026-11-04T16:00:00Z',
      reason: 'Continuar con incidencias abiertas',
      previousStatus: 'Completed',
      incidentsRemainOpen: true,
    },
  };
  render(<MemoryRouter><GovernedOperationStatusPill operation={recovered} /></MemoryRouter>);

  fireEvent.pointerEnter(screen.getByText('Desactivación · Fallos abiertos'));
  const tooltip = await screen.findByRole('tooltip');
  expect(tooltip.textContent).toContain('Se habilitaron nuevos cambios y se conservó el historial de fallos');
  expect(tooltip.textContent).not.toContain('OperabilityRecovered');
});

it('identifica cuántos trabajos derivados se están reintentando sin llamarlo asignación', () => {
  const retrying: GovernedOperationSummary = {
    ...operation,
    operationType: 'AssignRelation',
    presentationState: 'DerivedWorkRunning',
    childSummary: { ...operation.childSummary, total: 9, active: 9 },
    operationalRecovery: {
      version: 1,
      executionQueueItemId: operation.taskId,
      recoveredBySysUserId: '33333333-3333-4333-8333-333333333333',
      recoveredAt: '2026-11-04T16:00:00Z',
      reason: 'Reintentar los trabajos fallidos',
      previousStatus: 'Completed',
      incidentsRemainOpen: true,
    },
  };

  render(<MemoryRouter><GovernedOperationStatusPill operation={retrying} /></MemoryRouter>);

  expect(screen.getByText('Reintentando 9 trabajos derivados')).toBeTruthy();
  expect(screen.queryByText('Asignación · Fallos abiertos')).toBeNull();
});

it('vuelve al error derivado cuando el reintento terminó con fallos', () => {
  const failedAgain: GovernedOperationSummary = {
    ...operation,
    operationType: 'AssignRelation',
    presentationState: 'RequiresAttention',
    childSummary: { ...operation.childSummary, total: 9, active: 0, failed: 9 },
    operationalRecovery: {
      version: 1,
      executionQueueItemId: operation.taskId,
      recoveredBySysUserId: '33333333-3333-4333-8333-333333333333',
      recoveredAt: '2026-11-04T16:00:00Z',
      reason: 'Reintentar los trabajos fallidos',
      previousStatus: 'Completed',
      incidentsRemainOpen: true,
    },
  };

  render(<MemoryRouter><GovernedOperationStatusPill operation={failedAgain} /></MemoryRouter>);

  expect(screen.getByText('9 trabajos derivados con error')).toBeTruthy();
  expect(screen.queryByText(/en curso/i)).toBeNull();
});

it('prioriza el reintento activo sobre los fallos derivados todavía abiertos', () => {
  const retryingWithOpenFailures: GovernedOperationSummary = {
    ...operation,
    operationType: 'AssignRelation',
    presentationState: 'RequiresAttention',
    childSummary: { ...operation.childSummary, total: 9, active: 2, failed: 7 },
  };

  render(
    <MemoryRouter><GovernedOperationStatusPill operation={retryingWithOpenFailures} /></MemoryRouter>,
  );

  expect(screen.getByText('Reintentando 2 trabajos derivados')).toBeTruthy();
  expect(screen.queryByText(/trabajos derivados con error/i)).toBeNull();
  expect(governedOperationStatusLabel(retryingWithOpenFailures)).toBe('Reintentando trabajos derivados');
});

it('mapea todos los motivos de espera definidos por el contrato backend vigente', () => {
  const reasonCodes = [
    'ResourceBusy',
    'ParentExecutionPending',
    'ModelDependencyPending',
    'PredecessorPending',
    'StateConflict',
    'ExternalIdentityPending',
    'ExternalObservationPending',
    'OperabilityRecovered',
  ];

  reasonCodes.forEach(reason => expect(translateGovernedOperationWaitingReason(reason)).not.toBe(reason));
});

it('mantiene todas las etiquetas dinámicas dentro del ancho textual canónico', () => {
  const operationTypes = [
    'Create', 'UpdateAttributes', 'RotateCredentials', 'Activate', 'Deactivate', 'Delete',
    'ChangeTechnicalComposition', 'AssignRelation', 'RemoveRelation', 'Expire', 'Grant',
    'Revoke', 'ExtendValidity', 'Reconcile', 'Move', 'MoveOrganizationalPosition', 'RunManually',
  ];
  const states = [
    'PendingApproval', 'WaitingManual', 'Scheduled', 'WaitingPredecessor', 'WaitingResource', 'Queued',
    'Running', 'Retry', 'Failed', 'DispatchFailed', 'Cancelled', 'Rejected', 'Unknown',
  ];

  for (const operationType of operationTypes) {
    for (const presentationState of states) {
      const label = governedOperationCompactStatusLabel({ ...operation, operationType, presentationState });
      expect(label.length, label).toBeLessThanOrEqual(23);
    }
  }
});
