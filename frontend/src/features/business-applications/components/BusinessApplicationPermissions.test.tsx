// @vitest-environment jsdom
import { useState } from 'react';
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, RouterProvider } from 'react-router-dom';
import { afterEach, expect, it, vi } from 'vitest';
import { api } from '@/services/api';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { BusinessApplicationsProvider, useBusinessApplications } from '../context/BusinessApplicationsContext';
import { BusinessApplicationCatalogWorkspace } from './BusinessApplicationCatalogWorkspace';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';
import { governedOperationSummarySchema } from '@/shared/governed-operations/governedOperationSchema';

const actor = vi.hoisted(() => ({ roles: ['APPROVER'] as string[], grants: ['BusinessApplication.Read'],
  refreshResourcePermissions: async () => undefined }));
vi.mock('@/features/auth/AuthContext', async importOriginal => ({
  ...await importOriginal<typeof import('@/features/auth/AuthContext')>(),
  useAuth: () => ({ currentSysUser: { roles: actor.roles }, loading: false, sessionExpired: false,
    refreshResourcePermissions: actor.refreshResourcePermissions }),
  useGrantedResourcePermissions: () => actor.grants,
  useResourcePermission: (permission: string) => actor.grants.includes(permission)
    || actor.roles.some(role => role === 'SUPER_ADMIN' || role === 'IAM_ADMIN'),
}));
const application = { id: '11111111-1111-4111-8111-111111111111', code: 'APP-QA', name: 'Aplicación de prueba',
  status: 'Active', criticality: 'Medium', description: 'Original', rowVersion: 'AQ==', businessProcessIds: [] };
const relatedOperation = governedOperationSummarySchema.parse({
  taskId: '22222222-2222-4222-8222-222222222222',
  entityType: 'BusinessApplicationConnector',
  entityId: '33333333-3333-4333-8333-333333333333',
  operationType: 'AssignRelation',
  operationLabel: 'Asignar Conector',
  jobType: 'OperationalCatalogLifecycle',
  status: 'Paused',
  presentationState: 'Paused',
  summary: 'La relación con el Conector requiere atención.',
  requestedAt: '2026-11-24T12:00:00Z',
  availableAt: '2026-11-24T12:00:00Z',
  isPending: true,
  isTerminal: false,
  applied: false,
  effectiveState: 'Pending',
  childSummary: { total: 0, active: 0, failed: 0, completed: 0, cancelled: 0 },
});

afterEach(() => {
  cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals();
  actor.roles = ['APPROVER']; actor.grants = ['BusinessApplication.Read'];
});

function setup(state?: { applicationId?: string; mode: 'view' | 'edit' | 'create' }, withRelatedOperation = false) {
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} });
  vi.stubGlobal('matchMedia', vi.fn(() => ({ matches: false, addEventListener() {}, removeEventListener() {},
    addListener() {}, removeListener() {}, dispatchEvent: () => false })));
  vi.spyOn(api, 'list').mockImplementation(async (entity, page = 1, pageSize = 10) => ({
    items: entity === 'applications' ? [application] : [], total: entity === 'applications' ? 1 : 0, page, pageSize,
  }));
  vi.spyOn(api, 'get').mockResolvedValue(application);
  vi.spyOn(api, 'raw').mockImplementation(async path => {
    if (path.includes('/governedstates')) return withRelatedOperation ? [{
      entityId: application.id, isDeleted: false, governedOperations: [], pendingOperations: [relatedOperation],
    }] : [];
    if (path.startsWith('/api/resource-operation-policies/')) {
      const entityType = path.split('/').at(-1);
      const operations = ['Create', 'UpdateAttributes', 'UpdateConnectors', 'UpdateExternalIdentifier',
        'Activate', 'Deactivate', 'Delete', 'ChangeTechnicalComposition'];
      return { actionPolicies: operations.map(operationType => ({ entityType, operationType, mode: 'Immediate',
        requiredApprovalCount: 0, operationReasonMode: 'Hidden', operationReasonRequiredByApproval: false })) };
    }
    if (path.includes('timezone')) return { ianaId: 'America/Buenos_Aires', windowsId: 'Argentina Standard Time' };
    return { actionPolicies: [], items: [], total: 0, page: 1, pageSize: 50 };
  });
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  let controller!: ReturnType<typeof useBusinessApplications>;
  let refreshActor!: () => void;
  function Capture() { controller = useBusinessApplications(); return null; }
  function Harness() {
    const [, update] = useState(0); refreshActor = () => update(value => value + 1);
    return <UnsavedChangesNavigationProvider><QueryClientProvider client={client}>
      <BusinessApplicationsProvider initialTab="general"><SataxisDialogHost /><Capture />
        <BusinessApplicationCatalogWorkspace />
      </BusinessApplicationsProvider>
    </QueryClientProvider></UnsavedChangesNavigationProvider>;
  }
  const router = createMemoryRouter([{ path: '*', element: <Harness /> }], {
    initialEntries: [{ pathname: '/applications', state }],
  });
  render(<RouterProvider router={router} />);
  return { client, getController: () => controller, refreshActor };
}

it('muestra en Actividad operativa las tareas relacionadas consolidadas por la tabla', async () => {
  setup({ applicationId: application.id, mode: 'view' }, true);
  await screen.findByRole('textbox', { name: 'Descripción' });
  fireEvent.click(await screen.findByRole('button', { name: 'Ver 1 alerta relacionada' }));
  expect(screen.getByText('La relación con el Conector requiere atención.')).toBeTruthy();
});

it.each(['view', 'edit'] as const)('un aprobador sólo puede consultar, incluso con navegación %s', async mode => {
  const test = setup({ applicationId: application.id, mode });
  const description = await screen.findByRole('textbox', { name: 'Descripción' });
  await waitFor(() => expect(description).toHaveProperty('value', 'Original'));
  expect(description).toHaveProperty('disabled', true);
  expect(screen.queryByRole('button', { name: 'Editar' })).toBeNull();
  expect(screen.queryByRole('button', { name: /^Elimin/ })).toBeNull();
  expect(screen.queryByRole('button', { name: 'Guardar' })).toBeNull();
  expect(screen.queryByRole('button', { name: 'Crear aplicación' })).toBeNull();
  expect(await test.getController().createApplication()).toBe(false);
  expect(await test.getController().openApplication(application, 'edit')).toBe(false);
  expect(await test.getController().saveApplication()).toBe(false);
});

it('no abre un alta por estado de navegación sin permiso', async () => {
  const test = setup({ mode: 'create' }); await screen.findByText('1 resultado');
  expect(test.getController().appDraft).toBeNull();
  expect(screen.queryByRole('textbox', { name: 'Descripción' })).toBeNull();
});

it('permite editar la composición técnica de una Aplicación sin habilitar su perfil', async () => {
  actor.grants.push('TechnicalRole.Read', 'TechnicalPermission.Read', 'TechnicalRole.ChangeTechnicalComposition');
  const test = setup({ applicationId: application.id, mode: 'edit' });
  const description = await screen.findByRole('textbox', { name: 'Descripción' });
  await waitFor(() => expect(test.getController().appDraft?.id).toBe(application.id));
  expect(description).toHaveProperty('disabled', true);
  expect(test.getController().canManageTechnicalAccess).toBe(true);
  expect(screen.getByRole('button', { name: 'Guardar' })).toBeTruthy();
  await act(async () => { actor.grants.pop(); test.refreshActor(); });
  expect(test.getController().canManageTechnicalAccess).toBe(false);
  expect(screen.queryByRole('button', { name: 'Guardar' })).toBeNull();
});

it.each(['SUPER_ADMIN', 'IAM_ADMIN'])('conserva edición y borrador al perder y recuperar %s', async role => {
  actor.roles = [role];
  actor.grants.push('BusinessApplication.UpdateAttributes', 'TechnicalRole.Read', 'TechnicalPermission.Read', 'TechnicalRole.UpdateAttributes');
  const test = setup({ applicationId: application.id, mode: 'edit' });
  const description = await screen.findByRole('textbox', { name: 'Descripción' });
  await waitFor(() => expect(description).toHaveProperty('value', 'Original'));
  expect(description).toHaveProperty('disabled', false);
  fireEvent.change(description, { target: { value: 'Borrador conservado' } });
  const originalDraft = structuredClone(test.getController().appDraft);
  await act(async () => {
    actor.roles = ['APPROVER'];
    actor.grants = actor.grants.filter(key => key !== 'BusinessApplication.UpdateAttributes');
    test.refreshActor();
  });
  expect(test.getController().canEditApplication).toBe(true);
  expect(description).toHaveProperty('disabled', true);
  expect(description).toHaveProperty('value', 'Borrador conservado');
  expect(screen.queryByRole('button', { name: 'Guardar' })).toBeNull();
  expect(screen.getByText(/Ya no tenés permiso para guardar estos cambios/)).toBeTruthy();
  expect(await test.getController().saveApplication()).toBe(false);
  fireEvent.click(screen.getByRole('button', { name: 'Cerrar detalle' }));
  await screen.findByRole('dialog', { name: 'Cambios sin guardar' });
  fireEvent.click(screen.getByRole('button', { name: 'Seguir editando' }));
  await act(async () => { test.client.setQueryData(DOMAIN_QUERIES.businessApplications.keys.item(application.id),
    { ...application, rowVersion: 'Ag==', description: 'Cambio del servidor' }); });
  await act(async () => { actor.roles = [role]; actor.grants.push('BusinessApplication.UpdateAttributes'); test.refreshActor(); });
  expect(screen.getByRole('textbox', { name: 'Descripción' })).toHaveProperty('value', 'Borrador conservado');
  expect(test.getController().appDraft).toEqual(originalDraft);
  expect(screen.getByRole('button', { name: 'Guardar' })).toHaveProperty('disabled', false);
});
