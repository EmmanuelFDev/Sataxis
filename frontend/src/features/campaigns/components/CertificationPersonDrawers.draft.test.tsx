// @vitest-environment jsdom
import { useCallback, useRef, useState } from 'react';
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { createMemoryRouter, Link, Outlet, RouterProvider } from 'react-router-dom';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { SataxisDialogHost } from '@/features/dialogs/SataxisDialogs';
import { api } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import { UnsavedChangesNavigationProvider } from '@/shared/hooks/UnsavedChangesNavigationProvider';
import { useUnsavedChangesGuard } from '@/shared/hooks/useUnsavedChangesGuard';
import { certificationHierarchyRepository } from '../api/certificationHierarchyRepository';
import type { CertificationPersonResult, CertificationPersonResultMetrics } from '../domain/campaignTypes';
import type { CertificationItemAnnotation, HierarchyNode } from '../domain/certificationHierarchy.types';
import type { CertificationPersonReadSummary, CertificationPersonAccessPage } from '../domain/certificationPersonRead.types';
import type { CertificationReviewAccess } from '../domain/certificationAccessReview.types';
import { CertificationHierarchyPersonDrawer } from './CertificationHierarchyPersonDrawer';
import {
  CertificationPersonAccessDrawer,
  type CertificationPersonAccessDrawerTab,
} from './CertificationPersonAccessDrawer';

vi.mock('@/features/auth/AuthContext', () => ({
  useResourcePermission: () => true,
}));

const runId = '00000000-0000-0000-0000-000000000102' as EntityId;
const personId = '00000000-0000-0000-0000-000000000103' as EntityId;
const itemId = '00000000-0000-0000-0000-000000000104' as EntityId;
const metrics: CertificationPersonResultMetrics = { status: 'CertifiedWithoutFindings',totalItems: 1,evaluatedCount: 1,
  compliantCount: 1,findingCount: 0,notEvaluableCount: 0,evidenceComplete: true,withoutApplicableAccess: false };
const person: CertificationPersonResult = { person: { personPublicId: personId,personName: 'Persona histórica',employeeNumber: 'P-102',
  capturedAt: '2026-11-01T12:00:00Z',formalAssignments: [],laborRoles: [],agileRoles: [] },metrics,historicalContextAvailable: true };
const access: CertificationReviewAccess = { key: 'access-102',accountName: 'cuenta',accessKind: 'TechnicalPermission',accessCode: 'PERM-102',
  accessDisplayName: 'Acceso de prueba',accessComparisonResult: 'Compliant',expected: true,observed: true,criticality: 'Low',
  recommendation: '',evaluationExplanation: 'Acceso conforme',evidenceAvailable: true,certificationItemId: itemId };
const nominal: CertificationPersonReadSummary = { runId,personResult: person,nodeKey: '',technicalPlatformName: '',applicationName: '',
  accessCount: 1,deviationCount: 0,incidentCount: 0,maxEvidenceAttachmentBytes: 1024 };
const branch: CertificationPersonReadSummary = { ...nominal,nodeKey: 'node-102',technicalPlatformName: 'Plataforma',applicationName: 'Aplicación' };
const page: CertificationPersonAccessPage = { runId,nodeKey: '',personPublicId: personId,page: 1,pageSize: 20,total: 1,unfilteredTotal: 1,
  items: [{ key: access.key,evaluation: { ...access,canonicalKey: access.key,personId: 1,accountId: 1,technicalPlatformId: 1,
    businessApplicationId: 1,accessId: 1,expectedSources: [],observedSources: [],personName: person.person.personName,
    employeeNumber: person.person.employeeNumber,technicalPlatformName: 'Plataforma',applicationName: 'Aplicación',organizationUnitName: '',
    certificationItemId: itemId,fulfillmentTarget: null,effectiveCapabilities: [],technicalRoleResolutions: [],evaluationReasonCode: '',recipientResolution: null } }] };
const node: HierarchyNode = { key: branch.nodeKey,parentKey: 'role',type: 'Person',code: 'P-102',name: person.person.personName,
  isAdditionalLaborRoleGroup: false,hasChildren: false,depth: 5,
  statistics: { people: 1,ok: 1,deviation: 0,coverageIncomplete: 0,okPercentage: 100,deviationPercentage: 0,
    coverageIncompletePercentage: 0,noApplicableAccess: 0,noApplicableAccessPercentage: 0,accesses: 1,
    evaluatedAccesses: 1,compliantAccesses: 1,findings: 0,notEvaluableAccesses: 0 },
  person: { id: personId,employeeNumber: 'P-102',accounts: ['cuenta'],state: 'ok' } };
const saved: CertificationItemAnnotation = { annotationNumber: 1,comment: 'Comentario conservado',createdAt: '2026-11-01T12:00:00Z',
  createdBy: 'usuario',hasAttachment: false,fileName: '',contentType: '',fileSize: 0,contentHash: '' };
const clients: QueryClient[] = [];

function Harness({ hierarchy, outsideDirty = false, initialTab = 'resumen' }: {
  hierarchy: boolean;
  outsideDirty?: boolean;
  initialTab?: CertificationPersonAccessDrawerTab;
}) {
  const [open,setOpen] = useState(true);
  const closeGuard = useRef<(() => Promise<boolean>) | null>(null);
  const register = useCallback((guard: (() => Promise<boolean>) | null) => { closeGuard.current = guard; }, []);
  useUnsavedChangesGuard(outsideDirty,false,{ registerBeforeClose: false });
  async function close() { if (!closeGuard.current || await closeGuard.current()) setOpen(false); }
  return <><Link to="/other">Salir de pantalla</Link><div>Borrador exterior conservado</div>
    {open ? hierarchy
      ? <CertificationHierarchyPersonDrawer node={node} detail={branch} ianaTimeZone="UTC" loading={false} error=""
        onRetry={() => {}} onClose={() => { void close(); }} onBeforeCloseChange={register} />
      : <CertificationPersonAccessDrawer person={person} detail={nominal} ianaTimeZone="UTC" loading={false} error=""
        onRetry={() => {}} onClose={() => { void close(); }} onBeforeCloseChange={register} initialTab={initialTab} />
      : <div>Drawer cerrado</div>}
  </>;
}
function mount(hierarchy: boolean, outsideDirty = false, initialTab: CertificationPersonAccessDrawerTab = 'resumen') {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } }); clients.push(client);
  const router = createMemoryRouter([{ element: <QueryClientProvider client={client}><UnsavedChangesNavigationProvider>
    <Outlet /><SataxisDialogHost /></UnsavedChangesNavigationProvider></QueryClientProvider>,children: [
    { path: '/',element: <Harness hierarchy={hierarchy} outsideDirty={outsideDirty} initialTab={initialTab} /> },
    { path: '/other',element: <div>Otra pantalla</div> },
  ] }],{ initialEntries: ['/'] });
  render(<RouterProvider router={router} />); return router;
}
async function openComment() {
  fireEvent.click(screen.getByRole('tab',{ name: 'Accesos (1)' }));
  fireEvent.click(await screen.findByRole('button',{ name: 'Comentarios' }));
  return await screen.findByPlaceholderText<HTMLTextAreaElement>('Dejar un comentario...');
}
beforeEach(() => {
  vi.stubGlobal('ResizeObserver',class { observe() {} unobserve() {} disconnect() {} });
  vi.stubGlobal('matchMedia',(query: string) => ({ matches: false,media: query,onchange: null,addListener() {},removeListener() {},
    addEventListener() {},removeEventListener() {},dispatchEvent() { return true; } }));
  vi.spyOn(api,'raw').mockResolvedValue({ ...page,totalCount: 0 });
  vi.spyOn(certificationHierarchyRepository,'fetchAnnotations').mockResolvedValue([]);
  vi.spyOn(certificationHierarchyRepository,'createAnnotation').mockResolvedValue(saved);
});
afterEach(() => { cleanup();clients.splice(0).forEach(client => client.clear());vi.restoreAllMocks();vi.unstubAllGlobals(); });

it('drawer nominal: respeta Desvíos como pestaña inicial solicitada', () => {
  mount(false, false, 'findings');
  expect(screen.getByRole('tab', { name: 'Desvíos (0)' }).getAttribute('aria-selected')).toBe('true');
});

for (const hierarchy of [false,true]) {
  const label = hierarchy ? 'jerárquico' : 'nominal';
  it(`drawer ${label}: conserva comentario al rechazar cambio de pestaña y descarta una sola vez al aceptar`,async () => {
    mount(hierarchy);const input = await openComment();fireEvent.change(input,{ target: { value: 'Comentario conservado' } });
    const native = new Event('beforeunload',{ cancelable: true });window.dispatchEvent(native);expect(native.defaultPrevented).toBe(true);
    fireEvent.click(screen.getByRole('tab',{ name: 'Resumen' }));
    const confirmation = await screen.findByRole('dialog',{ name: 'Cambios sin guardar' });
    fireEvent.click(within(confirmation).getByRole('button',{ name: 'Seguir editando' }));
    await waitFor(() => expect(screen.queryByRole('dialog',{ name: 'Cambios sin guardar' })).toBeNull());
    expect(input.value).toBe('Comentario conservado');
    fireEvent.click(screen.getByRole('tab',{ name: 'Resumen' }));
    fireEvent.click(within(await screen.findByRole('dialog',{ name: 'Cambios sin guardar' })).getByRole('button',{ name: 'Descartar' }));
    await waitFor(() => expect(screen.queryByPlaceholderText('Dejar un comentario...')).toBeNull());
    expect(screen.getByRole('tab',{ name: 'Resumen' }).getAttribute('aria-selected')).toBe('true');
    fireEvent.click(screen.getByRole('button',{ name: 'Cerrar detalle' }));await screen.findByText('Drawer cerrado');
    expect(screen.queryByRole('dialog',{ name: 'Cambios sin guardar' })).toBeNull();
  });
  it(`drawer ${label}: un adjunto sin texto protege Escape y cerrar revisión`,async () => {
    mount(hierarchy);const input = await openComment();
    const fileInput = input.closest('form')!.querySelector<HTMLInputElement>('input[type="file"]')!;
    fireEvent.change(fileInput,{ target: { files: [new File(['evidencia'],'evidencia.txt',{ type: 'text/plain' })] } });
    fireEvent.keyDown(window,{ key: 'Escape' });
    fireEvent.click(within(await screen.findByRole('dialog',{ name: 'Cambios sin guardar' })).getByRole('button',{ name: 'Seguir editando' }));
    await waitFor(() => expect(screen.queryByRole('dialog',{ name: 'Cambios sin guardar' })).toBeNull());
    expect(screen.getByText('evidencia.txt')).not.toBeNull();
    fireEvent.click(screen.getByTitle('Cerrar revisión'));
    fireEvent.click(within(await screen.findByRole('dialog',{ name: 'Cambios sin guardar' })).getByRole('button',{ name: 'Descartar' }));
    await screen.findByRole('button',{ name: 'Comentarios' });expect(screen.queryByText('Drawer cerrado')).toBeNull();
  });
  it(`drawer ${label}: guarda fallida conserva el borrador y durante el guardado bloquea cerrar`,async () => {
    mount(hierarchy);const input = await openComment();fireEvent.change(input,{ target: { value: 'Comentario conservado' } });
    vi.mocked(certificationHierarchyRepository.createAnnotation).mockRejectedValueOnce(new Error('Fallo controlado'));
    fireEvent.click(screen.getByRole('button',{ name: 'Guardar' }));await screen.findByText('Fallo controlado');
    expect(input.value).toBe('Comentario conservado');
    let finish!: (value: CertificationItemAnnotation) => void;
    vi.mocked(certificationHierarchyRepository.createAnnotation).mockReturnValueOnce(new Promise(resolve => { finish = resolve; }));
    fireEvent.click(screen.getByRole('button',{ name: 'Guardar' }));
    await waitFor(() => expect(input.disabled).toBe(true));
    fireEvent.click(screen.getByRole('button',{ name: 'Cerrar detalle' }));
    expect(screen.queryByText('Drawer cerrado')).toBeNull();expect(screen.queryByRole('dialog',{ name: 'Cambios sin guardar' })).toBeNull();
    await act(async () => { finish(saved); });await waitFor(() => expect(input.value).toBe(''));
    fireEvent.click(screen.getByRole('button',{ name: 'Cerrar detalle' }));await screen.findByText('Drawer cerrado');
    expect(screen.queryByRole('dialog',{ name: 'Cambios sin guardar' })).toBeNull();
  });
  it(`drawer ${label}: su descarte no limpia otro borrador ni duplica confirmaciones al navegar`,async () => {
    const router = mount(hierarchy,true);const input = await openComment();fireEvent.change(input,{ target: { value: 'Comentario conservado' } });
    fireEvent.click(screen.getByRole('button',{ name: 'Cerrar detalle' }));
    const confirmation = await screen.findByRole('dialog',{ name: 'Cambios sin guardar' });
    await act(async () => { await router.navigate('/other'); });
    expect(screen.getAllByRole('dialog',{ name: 'Cambios sin guardar' })).toHaveLength(1);
    fireEvent.click(within(confirmation).getByRole('button',{ name: 'Descartar' }));await screen.findByText('Drawer cerrado');
    expect(router.state.location.pathname).toBe('/');expect(screen.getByText('Borrador exterior conservado')).not.toBeNull();
    fireEvent.click(screen.getByRole('link',{ name: 'Salir de pantalla' }));
    fireEvent.click(within(await screen.findByRole('dialog',{ name: 'Cambios sin guardar' })).getByRole('button',{ name: 'Seguir editando' }));
    await waitFor(() => expect(screen.queryByRole('dialog',{ name: 'Cambios sin guardar' })).toBeNull());
    expect(router.state.location.pathname).toBe('/');
  });
}
