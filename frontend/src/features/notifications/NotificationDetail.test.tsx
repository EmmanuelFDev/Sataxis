// @vitest-environment jsdom
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, RouterProvider } from 'react-router-dom';
import { useState } from 'react';
import { afterEach, expect, it, vi } from 'vitest';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import type { ChangeReviewContext } from '@/shared/governed-operations/changeReview';
import { api } from '@/services/api';
import { NotificationDetail } from './NotificationDetail';
import { NotificationCenterDrawer } from './NotificationCenterDrawer';
import type { NotificationDetail as Detail } from './notificationTypes';
import { notificationsApi } from './notificationsApi';
import { accessRemediationTasksApi } from '@/features/access-change-tasks/api/accessRemediationTasksApi';
import { accessChangeTasksApi } from '@/features/access-change-tasks/api/accessChangeTasksApi';

vi.mock('@/features/auth/AuthContext', () => ({ useAuth: () => ({ currentSysUser: { id: 'aprobador' } }) }));

function setup(
  configureOrActors?: ((detail: Detail) => void) | ChangeReviewContext['taskActors'],
  result = false,
  { waitingForReason = false, showBandeja = false, embedded = false } = {},
) {
  const taskActors = typeof configureOrActors === 'function' ? undefined : configureOrActors;
  const detail: Detail = {
    notification: { id: 'notice', kind: result ? 'ProcessResult' : 'ApprovalPending', title: 'Solicitud de aprobación', summary: 'Cambio solicitado',
      severity: 'Attention', occurredAt: '2026-10-31T12:00:00Z', receivedAt: '2026-10-31T12:00:00Z',
      isRead: true, readAt: null, isArchived: false, reference: 'REF', sourceType: 'Model', sourceId: 'task',
      resourceType: 'OrganizationUnit', resourceId: 'unit', rowVersion: 'AQ==', resourceDeleted: false,
      canApprove: !result, canReject: !result, requiresAction: !result, approvalWorkflowId: 'workflow', approvalLevel: 2,
      receiptReason: 'Aprobador del nivel activo',
      eventDateLabel: result ? 'Finalización' : 'Fecha del evento',
      state: { code: 'Pending', label: 'Pendiente', severity: 'Attention', description: '', decidedAt: null, decidedBy: null } },
    currentStatus: 'Pending', businessReference: '',
    context: { operation: 'Actualizar Unidad', resource: 'Sucursal de prueba', requestedBy: 'Solicitante',
      requestReason: 'Actualizar descripción', operationReasonAuthor: 'Autora del Motivo',
      operationReasonInitiator: 'Iniciador del cambio', observations: '', taskActors, changes: [{ field: 'Descripción', before: 'Anterior', after: 'Nueva' }] },
    approvalFlow: result ? null : { workflowId: 'workflow', operationLabel: 'Actualizar Unidad', policyName: 'Política de prueba', status: 'Pending',
      requiredApprovalCount: 2, approvalCount: 1, currentLevel: 2, canApprove: true, canReject: true },
    approvalSteps: result ? [] : [
      { level: 1, approver: 'Grupo 1', status: 'Approved', decidedBy: 'María Acosta', decidedAt: '2026-10-31T13:00:00Z', comment: 'Revisado' },
      { level: 2, approver: 'Nombre histórico del designado', approverType: 'User', approverUsername: 'aprobador',
        approverPersonName: 'Juan García', status: 'Pending', decidedBy: null, decidedAt: null, comment: null },
    ],
    resources: [{ kind: 'organizationUnit', id: 'unit', label: 'Unidad organizativa: Sucursal de prueba', parentId: null }],
  };
  if (waitingForReason) {
    detail.notification = { ...detail.notification, kind: 'AccessReasonPending', title: 'Motivo pendiente',
      sourceType: 'Access', sourceId: 'access-task', canApprove: false, canReject: false,
      requiresAction: true, approvalWorkflowId: null, approvalLevel: null };
    detail.accessReasonTaskRowVersion = 'AgAAAAAAAAA=';
    detail.approvalSteps = [];
  }
  if (typeof configureOrActors === 'function') configureOrActors(detail);
  vi.spyOn(api, 'raw').mockResolvedValue({ ianaId: 'America/Buenos_Aires', windowsId: 'Argentina Standard Time' });
  vi.spyOn(notificationsApi, 'detail').mockResolvedValue(detail);
  function Bandeja() {
    const [selectedId, setSelectedId] = useState<string | null>(null);
    return <NotificationCenterDrawer open onOpenChange={() => {}} detailId={selectedId}
      onDetailChange={setSelectedId} unreadCount={0} actionRequiredCount={2} archivedCount={0} />;
  }
  if (showBandeja) {
    const items = [
      detail.notification,
      { ...detail.notification, id: 'approval', kind: 'ApprovalPending', title: 'Solicitud de aprobación' },
      { ...detail.notification, id: 'registered', title: 'Motivo pendiente', requiresAction: false,
        state: { code: 'ReasonProvided', label: 'Motivo registrado', severity: 'Success' as const,
          description: '', decidedAt: null, decidedBy: null } },
    ];
    vi.spyOn(notificationsApi, 'list').mockResolvedValue({ items, total: items.length, page: 1, pageSize: 25, nextCursor: null });
  }
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  const router = createMemoryRouter([{ path: '*', element: <UnsavedChangesNavigationProvider>
    <QueryClientProvider client={client}><SataxisDialogHost />
      {showBandeja ? <Bandeja /> : <NotificationDetail id="notice" onClose={() => {}} embedded={embedded} />}
    </QueryClientProvider>
  </UnsavedChangesNavigationProvider> }]);
  render(<RouterProvider router={router} />);
  return { client, detail, router };
}

afterEach(() => { cleanup(); vi.restoreAllMocks(); });

it.each([
  ['approve', false], ['reject', false], ['approve', true], ['reject', true],
] as const)('envía la única designación automáticamente al %s (tarjeta: %s)', async (decision, inline) => {
  const target = { obligationId: 'grupo-admin', cycleId: 'ciclo', rowVersion: 'version' };
  const { detail } = setup(detail => {
    if (detail.approvalFlow) {
      detail.approvalFlow.eligibleObligationIds = [target.obligationId];
      detail.approvalFlow.steps = [{ ...target, level: 2, approver: 'Administradores SATAxis', approverType: 'Group',
        status: 'Pending', decidedBy: null, decidedAt: null, comment: null }];
    }
  }, false, { showBandeja: inline });
  const decide = vi.spyOn(accessChangeTasksApi, decision).mockResolvedValue({ id: 'task' });
  vi.spyOn(notificationsApi, 'state').mockResolvedValue(detail.notification);
  if (inline) {
    fireEvent.click(await screen.findByRole('tab', { name: /Pendientes/ }));
    const items = await screen.findAllByRole('listitem', { name: 'Solicitud de aprobación' });
    fireEvent.click(within(items[0]).getByRole('button', { name: 'Ver más' }));
  }
  const comment = await screen.findByRole('textbox', { name: 'Comentario de la decisión' });
  expect(screen.queryByText('Designación para votar')).toBeNull();
  expect(screen.queryAllByRole('combobox').filter(element => element.getAttribute('aria-label') !== 'Filtrar por nivel')).toHaveLength(0);
  fireEvent.change(comment, { target: { value: 'Revisión registrada' } });
  fireEvent.click(screen.getByRole('button', { name: decision === 'approve' ? 'Aprobar' : 'Rechazar' }));
  await waitFor(() => expect(decide).toHaveBeenCalledExactlyOnceWith('task', 'Revisión registrada', 'workflow', 2, target));
});

it.each([false,true])('ordena Recurso, Tipo y Datos afectados antes del proceso, con Avisos cerrado (integrado=%s)', async embedded => {
  setup(detail => {
    detail.notification.processSummary='El cambio se aplicó.';
    detail.notification.canApprove=false; detail.notification.canReject=false; detail.notification.requiresAction=false;
    detail.approvalFlow=null; detail.approvalSteps=[];
    detail.context!.event={operation:'Actualizar Unidad',resource:'Sucursal de prueba',primaryResource:null,outcome:'',
      facts:[{label:'Tipo de recurso',value:'Unidad organizativa',valueType:'Text'}]};
    detail.relatedNotifications=[{id:'inicio',title:'Inicio relacionado',kind:'ProcessStarted',occurredAt:detail.notification.occurredAt}];
  },true,{embedded});
  await screen.findByText('El cambio se aplicó.');
  const precedes=(first:Element,second:Element)=>Boolean(first.compareDocumentPosition(second)&Node.DOCUMENT_POSITION_FOLLOWING);
  expect(precedes(screen.getByText('Recurso',{exact:true}),screen.getByText('Tipo de recurso',{exact:true}))).toBe(true);
  expect(precedes(screen.getByText('Tipo de recurso',{exact:true}),screen.getByText('Solicitado por',{exact:true}))).toBe(true);
  expect(screen.getAllByText('Tipo de recurso',{exact:true})).toHaveLength(1);
  const process=screen.getByText('Detalle del proceso',{exact:true});
  expect(precedes(screen.getByRole('region',{name:'Datos afectados'}),process)).toBe(true);
  expect(precedes(process,screen.getByRole('region',{name:'Recursos relacionados'}))).toBe(true);
  expect(process.closest('details')?.open).toBe(false);
  const notices=screen.getByText('Avisos',{exact:true});
  expect(notices.closest('details')?.open).toBe(false);
  expect(screen.getByRole('link',{name:'Inicio relacionado'}).closest('details')).toBe(notices.closest('details'));
  expect(screen.getByRole('button',{name:'Copiar enlace'}).closest('details')).toBe(notices.closest('details'));
  fireEvent.click(notices);
  expect(screen.getByRole('link',{name:'Inicio relacionado'})).toBeTruthy();
  expect(screen.getByRole('button',{name:'Copiar enlace'})).toBeTruthy();
});

it.each(['Catalog', 'Model', 'Organization', 'Execution'])(
  'separa el final fallido del trabajo principal completado en %s', async sourceType => {
    setup(detail => {
      detail.notification = { ...detail.notification, sourceType, title: 'Cuenta creada: comprobación finalizada con errores',
        severity: 'Error', canApprove: false, canReject: false, requiresAction: false,
        state: { code: 'Failed', label: 'Error', severity: 'Error', description: '', decidedAt: null, decidedBy: null } };
      detail.currentStatus = 'Completed';
      detail.approvalSteps = [];
      detail.approvalFlow = null;
      if (detail.context) detail.context.eventSummary = 'La Cuenta lógica quedó creada en SATAxis. No se pudo completar la comprobación de identidad externa.';
    }, true);
    expect(await screen.findByText('Error')).toBeTruthy();
    expect(screen.getByText('Completado').closest('p')?.textContent).toBe('Trabajo principal: Completado');
    expect(screen.queryByText(/Estado actual del origen/)).toBeNull();
    expect(screen.getByText(/La Cuenta lógica quedó creada/)).toBeTruthy();
  },
);

it('conserva el estado de la solicitud de acceso sin presentarlo como trabajo principal', async () => {
  setup(detail => {
    detail.notification.sourceType = 'Access';
    detail.notification.state = { code: 'Failed', label: 'Error', severity: 'Error', description: '', decidedAt: null, decidedBy: null };
    detail.currentStatus = 'VerificationPending';
  }, true);
  expect((await screen.findByText('Pendiente de verificación')).closest('p')?.textContent)
    .toBe('Estado actual de la solicitud: Pendiente de verificación');
  expect(screen.queryByText(/Trabajo principal:/)).toBeNull();
});

it('no presenta un Conector eliminado como una solicitud ni como un trabajo principal', async () => {
  setup(detail => {
    detail.notification.sourceType = 'Connector';
    detail.notification.state = { code: 'Failed', label: 'Error', severity: 'Error', description: '', decidedAt: null, decidedBy: null };
    detail.currentStatus = 'Deleted';
  }, true);
  expect((await screen.findByText('Recurso eliminado')).closest('p')?.textContent)
    .toBe('Estado actual del origen: Recurso eliminado');
  expect(screen.queryByText(/Trabajo principal:|Estado actual de la solicitud:/)).toBeNull();
});

it('muestra el cambio breve de catálogo sin inventar tarea ni revelar el Motivo', async () => {
  setup(detail => {
    detail.notification = { ...detail.notification, kind: 'ProcessResult', sourceType: 'Catalog',
      resourceType: 'OrganizationUnitType', resourceId: 'type', title: 'Tipo de Unidad Organizativa creado',
      summary: 'Tipo directo. Operaciones aplicadas: Crear. El cambio de catálogo terminó sin trabajos de acceso derivados.',
      canApprove: false, canReject: false, requiresAction: false, approvalWorkflowId: null, approvalLevel: null,
      receiptReason: 'Solicitante del cambio de Tipo de Unidad Organizativa',
      state: { code: 'Completed', label: 'Completado', severity: 'Success', description: '', decidedAt: null, decidedBy: null } };
    delete detail.context;
    detail.canOpenOrigin = false;
    detail.currentStatus = null;
    detail.resources = [];
    detail.approvalFlow = null;
    detail.approvalSteps = [];
  }, true);
  await screen.findByText('Tipo de Unidad Organizativa creado');
  expect(screen.getByText('Completado')).toBeTruthy();
  expect(screen.getByText(/Tipo directo/)).toBeTruthy();
  expect(screen.queryByRole('button', { name: 'Aprobar' })).toBeNull();
  expect(screen.queryByText('Actualizar descripción')).toBeNull();
  expect(screen.queryByText('Antes')).toBeNull();
  expect(screen.queryByRole('link', { name: /origen/i })).toBeNull();
  expect(screen.getByRole('listitem').textContent).toBe('Solicitante del cambio de Tipo de Unidad Organizativa');
});

it.each(['ProcessResult', 'ProcessStarted', 'ProcessControl', 'ProcessAttention'] as const)(
  'explica las funciones coincidentes del destinatario de %s en el detalle básico', async kind => {
    const reasons = 'Solicitante del cambio; Responsable de Unidad Organizativa: Unidad A; Responsable de Posición Laboral: Posición A';
    setup(detail => {
      detail.notification = { ...detail.notification, kind, sourceType: 'Catalog',
        title: 'Cambio formal', receiptReason: reasons, canApprove: false, canReject: false, requiresAction: false };
      delete detail.context;
      detail.canOpenOrigin = false;
      detail.resources = [];
    }, true);
    expect(await screen.findByText('Recibió esta notificación por estas funciones:')).toBeTruthy();
    expect(screen.getAllByRole('listitem').map(item => item.textContent)).toEqual(reasons.split('; '));
    expect(screen.queryByText(/seleccionado como destinatario/)).toBeNull();
    expect(screen.queryByText('Actualizar descripción')).toBeNull();
    expect(screen.queryByRole('link', { name: /origen/i })).toBeNull();
  },
);

it('presenta el cambio aplicado con accesos pendientes y fecha del cambio', async () => {
  setup(detail => {
    detail.notification = { ...detail.notification, kind: 'ProcessStarted', sourceType: 'Catalog',
      title: 'Cambio de pareja Unidad–Posición: revisión de accesos pendiente de completar', eventDateLabel: 'Fecha del cambio', canApprove: false, canReject: false, requiresAction: false,
      state: { code: 'Started', label: 'Accesos pendientes', severity: 'Information', description: '', decidedAt: null, decidedBy: null } };
    delete detail.context;
    detail.canOpenOrigin = false;
    detail.currentStatus = null;
    detail.resources = [];
    detail.approvalFlow = null;
    detail.approvalSteps = [];
  });
  await screen.findByText('Cambio de pareja Unidad–Posición: revisión de accesos pendiente de completar');
  expect(screen.getByText('Fecha del cambio')).toBeTruthy();
  expect(screen.getByText('Inicio registrado')).toBeTruthy();
  expect(screen.queryByText('Finalizada')).toBeNull();
});

it.each(['Catalog', 'Model'])('muestra el control de %s sin otro inicio ni acciones de aprobación', async sourceType => {
  setup(detail => {
    detail.notification = { ...detail.notification, kind: 'ProcessControl', sourceType,
      title: 'Trabajo del cambio pausado', summary: 'Se confirmó la pausa manual de un trabajo de este cambio.',
      canApprove: false, canReject: false, requiresAction: false, approvalWorkflowId: null, approvalLevel: null,
      state: { code: 'Paused', label: 'Pausado', severity: 'Information', description: '', decidedAt: null, decidedBy: null } };
    delete detail.context;
    detail.canOpenOrigin = false;
    detail.resources = [];
  });
  await screen.findByRole('heading', { name: 'Trabajo del cambio pausado' });
  expect(screen.getByText('Pausado')).toBeTruthy();
  expect(screen.queryByText('Inicio')).toBeNull();
  expect(screen.queryByText('Finalizada')).toBeNull();
  expect(screen.queryByRole('button', { name: 'Aprobar' })).toBeNull();
  expect(screen.queryByRole('link', { name: /origen/i })).toBeNull();
});

it('muestra atención como operación pendiente y conserva el aviso sin decisiones de aprobación', async () => {
  setup(detail => {
    detail.notification = { ...detail.notification, kind: 'ProcessAttention', sourceType: 'Catalog',
      title: 'Consecuencias del cambio: requieren atención', summary: 'Un bloqueo nuevo requiere revisión. La operación sigue pendiente.',
      canApprove: false, canReject: false, requiresAction: false, approvalWorkflowId: null, approvalLevel: null,
      state: { code: 'RequiresAttention', label: 'Requiere atención', severity: 'Warning', description: '', decidedAt: null, decidedBy: null } };
    delete detail.context;
    detail.canOpenOrigin = false;
    detail.resources = [];
  });
  await screen.findByRole('heading', { name: 'Consecuencias del cambio: requieren atención' });
  expect(screen.getAllByText('Requiere atención').length).toBeGreaterThan(0);
  expect(screen.queryByText('Finalizada')).toBeNull();
  expect(screen.queryByRole('button', { name: 'Aprobar' })).toBeNull();
  expect(screen.queryByRole('button', { name: 'Rechazar' })).toBeNull();
});

it('permite consultar la tarea real del catálogo cuando el servidor autoriza su origen', async () => {
  setup(detail => {
    detail.notification = { ...detail.notification, sourceType: 'Catalog', canApprove: false, canReject: false,
      requiresAction: false, approvalWorkflowId: null, approvalLevel: null };
    detail.canOpenOrigin = true;
  }, true);
  const link = await screen.findByRole('link', { name: /Abrir trabajo de origen/ });
  expect(link.getAttribute('href')).toContain('task');
  expect(screen.getByText('Actualizar descripción')).toBeTruthy();
  expect(screen.queryByRole('button', { name: 'Aprobar' })).toBeNull();
});

it.each([
  ['LogicalAccountRequirement', 'AccessDeviation', 'Abrir Requisito de Cuenta', '/accessdeviations'],
  ['ConnectorProcess', 'Connector', 'Abrir Conector', '/connectors'],
  ['RegisteredRun', 'ReportRun', 'Abrir ejecución registrada', '/reportruns'],
  ['RegisteredRun', 'CertificationCampaignRun', 'Abrir ejecución registrada', '/certification'],
])('abre el recurso explícito de %s sólo cuando el servidor lo autoriza', async (sourceType, resourceType, label, path) => {
  setup(detail => {
    detail.notification = { ...detail.notification, sourceType, resourceType, resourceId: '11111111-1111-1111-1111-111111111111',
      canApprove: false, canReject: false, requiresAction: false, approvalWorkflowId: null, approvalLevel: null };
    detail.canOpenOrigin = true;
  }, true);
  expect((await screen.findByRole('link', { name: label })).getAttribute('href')).toContain(path);
  expect(screen.queryByRole('button', { name: 'Aprobar' })).toBeNull();
});

it('muestra un evento organizativo básico sin origen ni información privada', async () => {
  setup(detail => {
    detail.notification = { ...detail.notification, kind: 'OrganizationalEvent', sourceType: 'Organization',
      title: 'Retorno: cambio de Unidad/Posición iniciado', summary: 'Ana Fernández. Unidad B / Posición B → Unidad A / Posición A. Automático.',
      canApprove: false, canReject: false, requiresAction: false, approvalWorkflowId: null, approvalLevel: null,
      receiptReason: 'Responsable de Unidad de destino: Unidad A',
      state: { code: 'Started', label: 'Iniciado', severity: 'Information', description: '', decidedAt: null, decidedBy: null } };
    delete detail.context;
    detail.canOpenOrigin = false;
    detail.currentStatus = null;
    detail.resources = [];
    detail.approvalFlow = null;
    detail.approvalSteps = [];
  });
  await screen.findByText('Retorno: cambio de Unidad/Posición iniciado');
  expect(screen.getByText('Iniciado')).toBeTruthy();
  expect(screen.queryByRole('button', { name: 'Aprobar' })).toBeNull();
  expect(screen.queryByText('Actualizar descripción')).toBeNull();
  expect(screen.queryByText('Antes')).toBeNull();
  expect(screen.queryByRole('link', { name: /origen/i })).toBeNull();
  expect(screen.getByText(/Ana Fernández/)).toBeTruthy();
});

it('despliega el Motivo en la tarjeta y lo registra sin abrir el detalle', async () => {
  const { detail } = setup(undefined, true, { waitingForReason: true, showBandeja: true });
  const register = vi.spyOn(accessRemediationTasksApi, 'supplyOperationReason').mockImplementation(async () => {
    vi.mocked(notificationsApi.detail).mockResolvedValue({ ...detail, accessReasonTaskRowVersion: null,
      notification: { ...detail.notification, requiresAction: false } });
    vi.mocked(notificationsApi.list).mockResolvedValue({ items: [], total: 0, page: 1, pageSize: 25, nextCursor: null });
  });
  const registeredState = await screen.findByText('Motivo registrado');
  expect(registeredState.closest('[role="listitem"]')?.getAttribute('aria-label')).toBe('Ingreso de motivo');
  fireEvent.click(await screen.findByRole('tab', { name: /Pendientes/ }));
  const item = await screen.findByRole('listitem', { name: 'Ingreso de motivo' });
  const approval = screen.getByRole('listitem', { name: 'Solicitud de aprobación' });
  expect(within(approval).getByRole('group', { name: 'Decisión de aprobación' })).toBeTruthy();
  expect(within(approval).getByRole('button', { name: 'Ver detalle' })).toBeTruthy();
  expect(screen.queryByText('Motivo registrado')).toBeNull();
  expect(notificationsApi.list).toHaveBeenCalledWith(
    expect.objectContaining({ requiresAction: true }),
    true,
    expect.any(AbortSignal),
  );
  const inline = within(item).getByRole('group', { name: 'Ingreso de motivo' });
  const expand = within(inline).getByRole('button', { name: 'Ver más' });
  expect(expand.compareDocumentPosition(within(item).getByRole('button', { name: 'Ver detalle' }))
    & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  fireEvent.click(expand);
  const form = await within(inline).findByRole('form', { name: 'Registrar Motivo' });
  expect(screen.queryByRole('button', { name: 'Volver a notificaciones' })).toBeNull();
  const registerButton = within(form).getByRole('button', { name: 'Registrar Motivo' }) as HTMLButtonElement;
  expect(registerButton.disabled).toBe(true);
  fireEvent.change(within(form).getByRole('textbox'), { target: { value: 'Revocar acceso fuera de función' } });
  fireEvent.click(registerButton);
  await waitFor(() => expect(register).toHaveBeenCalledWith('access-task', 'AgAAAAAAAAA=', 'Revocar acceso fuera de función'));
  await waitFor(() => expect(screen.queryByRole('button', { name: 'Registrar Motivo' })).toBeNull());
  await waitFor(() => expect(screen.queryByRole('listitem', { name: 'Ingreso de motivo' })).toBeNull());
  expect(screen.queryByRole('button', { name: 'Aprobar' })).toBeNull();
});

it('conserva el Motivo al refrescar y pide revisar la versión nueva antes de registrarlo', async () => {
  const { client, detail } = setup(undefined, true, { waitingForReason: true });
  const register = vi.spyOn(accessRemediationTasksApi, 'supplyOperationReason').mockResolvedValue(undefined);
  const field = await screen.findByRole('textbox', { name: /^Motivo/ }) as HTMLTextAreaElement;
  fireEvent.change(field, { target: { value: 'Motivo que debe conservarse' } });
  const reload = new Event('beforeunload', { cancelable: true });
  window.dispatchEvent(reload);
  expect(reload.defaultPrevented).toBe(true);

  vi.mocked(notificationsApi.detail).mockResolvedValue({ ...detail, accessReasonTaskRowVersion: 'AwAAAAAAAAA=' });
  await act(async () => { await client.invalidateQueries({ queryKey: DOMAIN_QUERIES.notifications.keys.domain }); });
  const acceptVersion = await screen.findByRole('button', { name: 'Usar versión actual' });
  const button = screen.getByRole('button', { name: 'Registrar Motivo' }) as HTMLButtonElement;
  expect(field.value).toBe('Motivo que debe conservarse');
  expect(button.disabled).toBe(true);
  fireEvent.click(acceptVersion);
  expect(button.disabled).toBe(false);
  fireEvent.click(button);
  await waitFor(() => expect(register).toHaveBeenCalledWith('access-task', 'AwAAAAAAAAA=', 'Motivo que debe conservarse'));
});

it('conserva el borrador al plegar la tarjeta y protege el cambio a Ver detalle', async () => {
  setup(undefined, true, { waitingForReason: true, showBandeja: true });
  fireEvent.click(await screen.findByRole('tab', { name: /Pendientes/ }));
  const item = await screen.findByRole('listitem', { name: 'Ingreso de motivo' });
  fireEvent.click(within(item).getByRole('button', { name: 'Ver más' }));
  const field = () => within(item).findByRole<HTMLTextAreaElement>('textbox', { name: /^Motivo/ });
  fireEvent.change(await field(), { target: { value: 'Motivo sin guardar' } });
  fireEvent.click(within(item).getByRole('button', { name: 'Ver menos' }));
  expect(within(item).queryByRole('textbox', { name: /^Motivo/ })).toBeNull();
  fireEvent.click(within(item).getByRole('button', { name: 'Ver más' }));
  expect((await field()).value).toBe('Motivo sin guardar');
  fireEvent.click(within(item).getByRole('button', { name: 'Ver detalle' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  await waitFor(() => expect(screen.queryByRole('button', { name: 'Seguir editando' })).toBeNull());
  expect((await field()).value).toBe('Motivo sin guardar');
  fireEvent.click(within(item).getByRole('button', { name: 'Ver detalle' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  expect(await screen.findByRole('heading', { name: 'Ingreso de motivo' })).toBeTruthy();
  expect(screen.queryByRole('listitem', { name: 'Ingreso de motivo' })).toBeNull();
  expect((await screen.findByRole<HTMLTextAreaElement>('textbox', { name: /^Motivo/ })).value).toBe('');
});

it.each([false, true])('muestra una sola vez al aprobador de un nivel pendiente, historial=%s', async embedded => {
  setup(detail => {
    detail.notification.approvalLevel = 1;
    detail.approvalSteps = [{ ...detail.approvalSteps[1], level: 1 }];
    if (detail.approvalFlow) Object.assign(detail.approvalFlow, { requiredApprovalCount: 1, approvalCount: 0, currentLevel: 1 });
  }, false, { embedded });
  const account = await screen.findByText('aprobador (Juan García)');
  const progress = within(screen.getByRole('region', { name: 'Avance de aprobación' }));
  expect(progress.getByText('Cuenta / Persona')).toBeTruthy();
  expect(progress.getByText('aprobador (Juan García)')).toBe(account);
  expect(screen.getByText('Aviso del nivel 1 de aprobación.')).toBeTruthy();
  expect(screen.queryByText(/Recibió esta notificación/)).toBeNull();
  expect(screen.queryByText('Nombre histórico del designado')).toBeNull();
});

it.each([false, true])('presenta una sola cuenta con su Persona en la notificación, resultado=%s', async result => {
  const requester = { userId: 'requester', username: 'admin', personName: 'Ana Acosta', isSystem: false };
  setup({ requester, initiator: requester, reasonAuthor: requester }, result);
  expect(await screen.findByText('admin (Ana Acosta)')).toBeTruthy();
  expect(screen.queryByText('admin', { exact: true })).toBeNull();
  expect(screen.queryByText('Iniciador')).toBeNull();
  expect(screen.queryByText('Autor del Motivo')).toBeNull();
  expect(screen.getByText('Actualizar descripción')).toBeTruthy();
});

it.each([false, true])('conserva la autoría diferente junto al Motivo en la notificación, resultado=%s', async result => {
  const requester = { userId: 'requester', username: 'admin', personName: 'Ana Acosta', isSystem: false };
  const author = { userId: 'author', username: 'jgarcia', personName: 'Juan García', isSystem: false };
  setup({ requester, initiator: requester, reasonAuthor: author }, result);
  expect((await screen.findByText('jgarcia')).nextElementSibling?.textContent).toBe('Juan García');
  expect(screen.getByText('Aportado por')).toBeTruthy();
  expect(screen.getByText('admin (Ana Acosta)')).toBeTruthy();
  expect(screen.queryByText('Iniciador')).toBeNull();
});

it('comparte revisión, progreso y recursos y deja el comentario al final conservando el evento histórico', async () => {
  setup();
  const comment = await screen.findByRole('textbox', { name: 'Comentario de la decisión' });
  expect(screen.getByText('Comentario de la decisión', { selector: 'label' })).toBeTruthy();
  expect(screen.getByText('Actualizar descripción')).toBeTruthy();
  const related = screen.getByRole('link', { name: 'Abrir Unidad organizativa: Sucursal de prueba' });
  const title = screen.getByRole('heading', { name: 'Solicitud de aprobación' });
  expect(title).toBeTruthy();
  expect(title.closest('header')?.textContent).not.toContain('·');
  expect(title.closest('header')?.textContent).not.toContain('31/10/2026');
  expect(screen.getByText('Fecha del evento')).toBeTruthy();
  expect(screen.getByText('Autora del Motivo')).toBeTruthy();
  expect(screen.getByText('Iniciador del cambio')).toBeTruthy();
  expect(screen.getByText('Antes')).toBeTruthy(); expect(screen.getByText('Después')).toBeTruthy();
  expect(screen.getByText(/María Acosta/)).toBeTruthy(); expect(screen.getByText(/Revisado/)).toBeTruthy();
  expect(screen.queryByText('Fecha de decisión:')).toBeNull();
  expect(screen.getByLabelText('Avance de aprobación').querySelector('footer')?.className).toContain('text-xs');
  const operation = screen.getByText('Operación');
  const affectedData = screen.getByRole('heading', { name: 'Datos afectados' });
  const affectedResources = screen.getByRole('heading', { name: 'Recursos relacionados' });
  const approval = screen.getByRole('heading', { name: 'Política aplicada' });
  expect(operation.compareDocumentPosition(affectedData) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  expect(affectedData.compareDocumentPosition(affectedResources) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  expect(affectedResources.compareDocumentPosition(approval) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  expect(related.compareDocumentPosition(comment) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  expect(screen.getByText(/María Acosta/).compareDocumentPosition(comment) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
});

it('ubica el resultado aprobado después de datos y recursos y lo separa de la ejecución', async () => {
  setup(detail => {
    detail.notification.kind = 'ApprovalResolved';
    detail.notification.title = 'Solicitud aprobada';
    detail.notification.summary = 'Se completaron todos los niveles de aprobación.';
    detail.notification.canApprove = false;
    detail.notification.canReject = false;
    detail.notification.requiresAction = false;
    detail.notification.state = { code: 'Approved', label: 'Aprobada', severity: 'Success', description: '',
      decidedAt: '2026-11-06T22:16:45Z', decidedBy: 'Ana Acosta' };
    if (detail.approvalFlow) {
      detail.approvalFlow.status = 'Approved';
      detail.approvalFlow.approvalCount = 2;
      detail.approvalFlow.canApprove = false;
      detail.approvalFlow.canReject = false;
    }
    detail.approvalSteps[1] = { level: 2, approver: 'Grupo 2', approverType: 'Group', status: 'Approved',
      decidedBy: 'Juan Pérez', decidedAt: '2026-11-06T22:16:45Z', comment: null };
  });

  const result = await screen.findByRole('heading', { name: 'Resultado de la aprobación' });
  const resources = screen.getByRole('heading', { name: 'Recursos relacionados' });
  const approval = screen.getByRole('heading', { name: 'Política aplicada' });
  expect(resources.compareDocumentPosition(result) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  expect(result.compareDocumentPosition(approval) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  expect(screen.getByText('La ejecución del cambio se informa por separado.')).toBeTruthy();
  expect(screen.queryByRole('button', { name: 'Aprobar' })).toBeNull();
  expect(screen.queryByText(/Recibió esta notificación/)).toBeNull();
});

it('conserva fecha, estado y acceso al trabajo desde el historial cuando falta el contexto del cambio', async () => {
  const { router } = setup(detail => {
    detail.context = undefined;
    detail.businessReference = 'Solicitud histórica de prueba';
  }, false, { embedded: true });
  const event = await screen.findByRole('region', { name: 'Información de la notificación' });
  expect(within(event).getByText('Fecha del evento')).toBeTruthy();
  expect(within(event).getByText('Pendiente')).toBeTruthy();
  expect(screen.getByText('Solicitud histórica de prueba')).toBeTruthy();
  expect(screen.getByText('La comparación del cambio no está disponible. Podés consultar los datos registrados en este aviso.')).toBeTruthy();

  const field = screen.getByRole<HTMLTextAreaElement>('textbox', { name: 'Comentario de la decisión' });
  fireEvent.change(field, { target: { value: 'Comentario sin guardar' } });
  const origin = screen.getByRole('link', { name: 'Abrir trabajo de origen' });
  fireEvent.click(origin);
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  await waitFor(() => expect(screen.queryByRole('button', { name: 'Seguir editando' })).toBeNull());
  expect(router.state.location.pathname).toBe('/');
  expect(field.value).toBe('Comentario sin guardar');

  fireEvent.click(origin);
  fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  await waitFor(() => expect(router.state.location.pathname).toBe('/access-change-tasks'));
});

it('conserva el rechazo sin presentarlo como una ejecución', async () => {
  setup(detail => {
    detail.notification.kind = 'ApprovalResolved';
    detail.notification.title = 'Solicitud rechazada';
    detail.notification.summary = 'La solicitud fue rechazada.';
    detail.notification.canApprove = false;
    detail.notification.canReject = false;
    detail.notification.requiresAction = false;
    detail.notification.state = { code: 'Rejected', label: 'Rechazada', severity: 'Error', description: '',
      decidedAt: '2026-11-06T22:16:45Z', decidedBy: 'Ana Acosta' };
    if (detail.approvalFlow) {
      detail.approvalFlow.status = 'Rejected';
      detail.approvalFlow.canApprove = false;
      detail.approvalFlow.canReject = false;
    }
    detail.approvalSteps[1] = { level: 2, approver: 'Grupo 2', approverType: 'Group', status: 'Rejected',
      decidedBy: 'Juan Pérez', decidedAt: '2026-11-06T22:16:45Z', comment: 'No corresponde' };
  });

  await screen.findByText('La solicitud fue rechazada.');
  expect(screen.getByText('Rechazada')).toBeTruthy();
  expect(screen.getByText(/No corresponde/)).toBeTruthy();
  expect(screen.queryByText('La ejecución del cambio se informa por separado.')).toBeNull();
  expect(screen.queryByRole('button', { name: 'Rechazar' })).toBeNull();
});

it('aplica el mismo orden a un resultado de proceso', async () => {
  setup(detail => {
    detail.notification.kind = 'ProcessResult';
    detail.notification.eventDateLabel = 'Finalización';
    detail.notification.title = 'Actualización de centro de costo';
    detail.notification.summary = 'Finalizado correctamente';
    detail.notification.canApprove = false;
    detail.notification.canReject = false;
    detail.notification.requiresAction = false;
    detail.notification.state = { code: 'Completed', label: 'Completado', severity: 'Success', description: '',
      decidedAt: null, decidedBy: null };
    if (detail.context) detail.context.event = {
      operation: 'Actualizar Unidad', resource: 'Sucursal de prueba', outcome: 'Completed', primaryResource: null,
      facts: [
        { label: 'Fecha solicitada', value: '2026-10-31T11:00:00Z', valueType: 'DateTime' },
        { label: 'Nombre propuesto', value: 'Sucursal actualizada', valueType: 'Text' },
      ],
    };
    detail.approvalFlow = null;
    detail.approvalSteps = [];
  });

  const operation = await screen.findByText('Operación');
  const status = screen.getByText('Completado');
  const affectedData = screen.getByRole('heading', { name: 'Datos afectados' });
  const resources = screen.getByRole('heading', { name: 'Recursos relacionados' });
  const result = screen.getByText('Resultado de la operación');
  expect(status.compareDocumentPosition(operation) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  expect(status.compareDocumentPosition(affectedData) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  expect(affectedData.compareDocumentPosition(resources) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  expect(result.compareDocumentPosition(operation) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  const eventData = screen.getByLabelText('Datos del evento');
  expect(eventData.className).toContain('mt-0');
  expect(eventData.className).toContain('gap-3');
  expect(eventData.className).toContain('pb-4');
  expect(eventData.className).not.toContain('mt-1.5');
  expect(screen.getByText('Finalización')).toBeTruthy();
  const requested = screen.getByText('Solicitada');
  const finalized = screen.getByText('Finalización');
  expect(operation.compareDocumentPosition(requested) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  expect(finalized.compareDocumentPosition(requested) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  expect(requested.compareDocumentPosition(affectedData) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  expect(eventData.textContent).not.toContain('Fecha solicitada');
});

it('muestra el set y el resultado de la carga sin una comparación ni un motivo vacíos', async () => {
  setup(detail => {
    detail.notification.sourceType = 'Execution';
    detail.notification.title = 'Cargar datos de prueba';
    const context = detail.context!;
    context.operation = 'Cargar datos de prueba';
    context.resource = 'Demo';
    context.requestReason = '';
    context.operationReasonAuthor = undefined;
    context.operationReasonInitiator = undefined;
    context.changes = [];
    context.event = { operation: context.operation, resource: context.resource, outcome: 'Completado', primaryResource: null,
      facts: [{ label: 'Identidades', value: '194', valueType: 'Text' }] };
  }, true);

  await screen.findByRole('heading', { name: 'Cargar datos de prueba' });
  expect(screen.getByText('Demo')).toBeTruthy();
  expect(screen.getByText('194')).toBeTruthy();
  expect(screen.queryByRole('heading', { name: 'Datos afectados' })).toBeNull();
  expect(screen.queryByText('Sin motivo registrado')).toBeNull();
});

it.each([true, false])('distingue el contexto público del motivo privado sin afirmar su ausencia: %s', isPublicEventSnapshot => {
  setup(detail => {
    detail.notification.sourceType = 'Catalog';
    detail.notification.title = 'Política de Acceso actualizada';
    const context = detail.context!;
    context.resource = 'Política de prueba';
    context.resourceType = '';
    context.requestReason = '';
    context.isPublicEventSnapshot = isPublicEventSnapshot;
    context.changes = [{ field: 'Nombre', before: 'Nombre anterior', after: 'Nombre aplicado' }];
  }, true);
  return waitFor(() => {
    expect(screen.getByText('Política de prueba')).toBeTruthy();
    expect(screen.getByRole('gridcell', { name: 'Nombre anterior' })).toBeTruthy();
    expect(screen.getByRole('gridcell', { name: 'Nombre aplicado' })).toBeTruthy();
    expect(Boolean(screen.queryByText('Sin motivo registrado'))).toBe(!isPublicEventSnapshot);
    expect(Boolean(screen.queryByText('Motivo de la solicitud'))).toBe(!isPublicEventSnapshot);
  });
});

it('muestra una vez el destino y las fechas del traslado y conserva otros datos del evento', async () => {
  setup(detail => {
    const context = detail.context!;
    context.changePresentation = 'Comparison';
    context.changes = [
      { field: 'Unidad/Posición', before: 'Origen / Posición', after: 'Destino / Posición' },
      { field: 'Fecha efectiva del traslado', before: 'Sin programación', after: '2026-10-31T15:00:00Z', valueType: 'DateTime' },
      { field: 'Retorno previsto', before: 'Sin programación', after: '2026-10-31T16:00:00Z', valueType: 'DateTime' },
    ];
    context.event = {
      operation: 'Trasladar Unidad/Posición', resource: 'Identidad de prueba', outcome: 'Completed', primaryResource: null,
      facts: [
        { label: 'Destino', value: 'Destino', valueType: 'Text' },
        { label: 'Fecha solicitada', value: '2026-10-31T12:00:00-03:00', valueType: 'DateTime' },
        { label: 'Retorno previsto', value: '2026-10-31T16:00:00Z', valueType: 'DateTime' },
        { label: 'Verificación', value: 'Conserva el dato propio del evento', valueType: 'Text' },
      ],
    };
  }, true);

  const changes = within(await screen.findByRole('region', { name: 'Datos afectados' }));
  expect(changes.getByText('Destino / Posición')).toBeTruthy();
  expect(changes.getByText('Fecha efectiva del traslado')).toBeTruthy();
  expect(screen.getAllByText('Retorno previsto')).toHaveLength(1);
  expect(screen.queryByText('Solicitada')).toBeNull();
  const event = within(screen.getByLabelText('Datos del evento'));
  expect(event.queryByText('Destino')).toBeNull();
  expect(event.getByText('Conserva el dato propio del evento')).toBeTruthy();
});

it('un refetch no bloquea la decisión ni borra el comentario; un error conserva el detalle y permite recuperarlo', async () => {
  const { client, detail } = setup();
  const field = await screen.findByRole('textbox', { name: 'Comentario de la decisión' }) as HTMLTextAreaElement;
  fireEvent.change(field, { target: { value: 'Observaciones conservadas' } });
  let resolve!: (detail: Detail) => void;
  vi.mocked(notificationsApi.detail).mockImplementation(() => new Promise(done => { resolve = done; }));
  let refresh!: Promise<void>;
  await act(async () => { refresh = client.invalidateQueries({ queryKey: DOMAIN_QUERIES.notifications.keys.domain }); });
  expect((screen.getByRole('button', { name: 'Aprobar' }) as HTMLButtonElement).disabled).toBe(false);
  expect(field.disabled).toBe(false);
  await act(async () => { resolve(detail); await refresh; });
  vi.mocked(notificationsApi.detail).mockRejectedValue(new Error('Conexión interrumpida'));
  await act(async () => { await client.invalidateQueries({ queryKey: DOMAIN_QUERIES.notifications.keys.domain }); });
  await screen.findByText('No se pudo actualizar la notificación. Se conserva la última información disponible.');
  expect(screen.getByText('Antes')).toBeTruthy(); expect(field.value).toBe('Observaciones conservadas');
  expect(field.disabled).toBe(false);
  expect((screen.getByRole('button', { name: 'Aprobar' }) as HTMLButtonElement).disabled).toBe(true);
  vi.mocked(notificationsApi.detail).mockResolvedValue(detail);
  await act(async () => { await client.invalidateQueries({ queryKey: DOMAIN_QUERIES.notifications.keys.domain }); });
  await waitFor(() => expect((screen.getByRole('button', { name: 'Aprobar' }) as HTMLButtonElement).disabled).toBe(false));
  expect(field.value).toBe('Observaciones conservadas');
});

it.each([
  ['Fecha de registro', 'Anotación de Certificación registrada'],
  ['Fecha de verificación humana', 'Verificación humana de Certificación registrada'],
])('usa la fecha semántica del servidor para %s', async (eventDateLabel, title) => {
  setup(detail => {
    detail.notification = { ...detail.notification, sourceType: 'RegisteredRun', resourceType: 'CertificationCampaignRun',
      resourceId: 'run', title, eventDateLabel, canApprove: false, canReject: false, requiresAction: false };
    delete detail.context;
    detail.canOpenOrigin = false; detail.resources = []; detail.approvalFlow = null; detail.approvalSteps = [];
  }, true);
  expect(await screen.findByText(eventDateLabel)).toBeTruthy();
  expect(screen.queryByText('Finalización')).toBeNull();
});

it('muestra el acceso explícito separado de la Cuenta y del destino', async () => {
  setup(detail => {
    detail.notification = { ...detail.notification, sourceType: 'Access', kind: 'AccessExecutionResult',
      title: 'Ejecución de acceso registrada: Revocar Permiso Técnico', canApprove: false, canReject: false, requiresAction: false };
    detail.context!.event = { operation: 'Revocar Permiso Técnico', resource: 'Ana', primaryResource: null, outcome: '',
      facts: [{ label: 'Acceso', value: 'Cobranza', valueType: 'Text' }, { label: 'Cuenta', value: 'ana.ad', valueType: 'Text' },
        { label: 'Destino', value: 'AD Nova', valueType: 'Text' }] };
    detail.approvalFlow = null; detail.approvalSteps = [];
  }, true);
  const facts = await screen.findByLabelText('Datos del evento');
  expect(within(facts).getByText('Acceso')).toBeTruthy(); expect(within(facts).getByText('Cobranza')).toBeTruthy();
  expect(within(facts).getByText('ana.ad')).toBeTruthy(); expect(within(facts).getByText('AD Nova')).toBeTruthy();
});


it('protege el comentario antes de abrir un aviso relacionado y conserva el borrador al rechazar', async () => {
  const related = '11234567-89ab-4cde-8fab-0123456789ab';
  const { router } = setup(detail => { detail.relatedNotifications = [{ id: related, kind: 'ProcessStarted', title: 'Inicio del cambio', occurredAt: detail.notification.occurredAt }]; });
  const field = await screen.findByRole<HTMLTextAreaElement>('textbox', { name: 'Comentario de la decisión' });
  fireEvent.change(field, { target: { value: 'Comentario conservado' } });
  fireEvent.click(screen.getByText('Avisos', { exact: true }));
  fireEvent.click(screen.getByRole('link', { name: 'Inicio del cambio' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Seguir editando' }));
  await waitFor(() => expect(screen.queryByRole('button', { name: 'Seguir editando' })).toBeNull());
  expect(field.value).toBe('Comentario conservado');
  expect(router.state.location.pathname).toBe('/');
  fireEvent.click(screen.getByRole('link', { name: 'Inicio del cambio' }));
  fireEvent.click(await screen.findByRole('button', { name: 'Descartar' }));
  await waitFor(() => expect(router.state.location.search).toBe('?notice=' + related));
  expect(router.state.location.pathname).toBe('/notifications');
});

it('muestra la síntesis breve sin añadir explicaciones de almacenamiento', async () => {
  setup(detail => {
    detail.notification.summary = 'A'.repeat(4000);
    detail.context!.eventSummary = 'Síntesis pública breve';
  }, true);
  expect(await screen.findByText('Síntesis pública breve')).toBeTruthy();
  expect(screen.queryByText('El resumen conservado alcanzó su límite de longitud. El origen puede conservar más detalle.')).toBeNull();
});

it('evita repetir la operación del título y sólo quita los conteos de alcance que coinciden con la lista', async () => {
  setup(detail => {
    detail.notification.title = 'Sincronizar accesos';
    detail.context!.operation = 'Sincronizar accesos';
    detail.context!.isRequestedScope = true;
    detail.context!.changes = [{ field: 'Cuentas', before: 'Ninguno', after: 'Cuenta A',
      afterValue: { kind: 'References', items: [{ key: 'A', text: 'Cuenta A', properties: [], hasProtectedContent: false }] } }];
    detail.context!.event = { operation: 'Sincronizar accesos', resource: 'Identidad A', outcome: '', primaryResource: null,
      facts: [{ label: 'Cuentas', value: '1', valueType: 'Text' }, { label: 'Destinos', value: '2', valueType: 'Text' }] };
  }, true);
  const event = await screen.findByLabelText('Datos del evento');
  expect(within(event).queryByText('Cuentas')).toBeNull();
  expect(within(event).getByText('Destinos')).toBeTruthy();
  expect(screen.queryByText('Operación')).toBeNull();
  expect(screen.getByRole('heading', { name: 'Alcance solicitado' })).toBeTruthy();
});
