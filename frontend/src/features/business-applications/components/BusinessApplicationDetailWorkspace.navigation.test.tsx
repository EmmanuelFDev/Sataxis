// @vitest-environment jsdom
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { useState, type ReactNode } from 'react';
import { afterEach, expect, it, vi } from 'vitest';
import { SplitLayoutContext, type SplitLayoutContextType } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import { useBusinessApplications } from '../context/BusinessApplicationsContext';
import { BusinessApplicationDetailWorkspace } from './BusinessApplicationDetailWorkspace';

vi.mock('../context/BusinessApplicationsContext', () => ({
  useBusinessApplications: vi.fn(),
}));
vi.mock('./ApplicationConnectorsSelector', () => ({
  ApplicationConnectorsSelector: () => <div>Contenido de Conectores</div>,
}));
vi.mock('./BusinessApplicationDetailPanels', () => ({
  TechnicalPermissionsTab: () => null,
  TechnicalRolesTab: () => null,
}));
vi.mock('@/shared/ui/SplitLayout/EditableDetailPanel', () => ({
  EditableDetailPanel: ({ children }: { children: () => ReactNode }) => <>{children()}</>,
}));
vi.mock('./ApplicationGeneralFields', () => ({ ApplicationGeneralFields: () => <div>Contenido general</div> }));
vi.mock('./ApplicationResponsibleFields', () => ({ ApplicationResponsibleFields: () => <div>Contenido de Responsables</div> }));
vi.mock('@/features/business-processes', () => ({
  BusinessProcessDualListSelector: () => <div>Contenido de Procesos de negocio</div>,
}));
vi.mock('@/shared/ui/OperationalAlerts', () => ({ OperationalAlerts: () => null }));
vi.mock('@/shared/ui/FormLayout/FormLayout', () => ({ FormLayout: ({ children }: { children: ReactNode }) => <>{children}</> }));
vi.mock('@/features/technical-relations', () => ({ TechnicalRelationsTab: () => null }));
vi.mock('@/shared/ui/FullscreenFormHeader', () => ({ FullscreenFormHeader: () => null }));

afterEach(() => {
  cleanup();
  vi.clearAllMocks();
});

const application = { id: 'app-1', code: 'APP-1', name: 'Aplicación de prueba', status: 'Active' };

function Harness({ detailOpen }: { detailOpen: boolean }) {
  const [activeTab, setActiveTab] = useState('general');
  vi.mocked(useBusinessApplications).mockReturnValue({
    canManageApplications: true,
    canManageTechnicalAccess: true,
    canReadTechnicalAccess: true,
    canEditApplication: true,
    applicationPermissions: { read: true, create: true, update: true, activate: true, deactivate: true, delete: true },
    canChangeConnectors: true,
    canChangeExternalIdentifier: true,
    detail: {
      application,
      links: [],
      technicalRoles: [],
      technicalPermissions: [],
      technicalRolePermissions: [],
      technicalRoleCompositions: [],
      persons: [],
    },
    technicalDrafts: { busy: false, projected: null },
    connectorMap: new Map(),
    connectors: [],
    loadingConnectors: false,
    personMap: new Map(),
    activeTab,
    setActiveTab,
    loadingDetail: false,
    detailAvailability: { connectors: true, accessModel: true },
    detailUnavailable: false,
    setAppDraft: vi.fn(),
    buildAppDraft: () => ({ ...application, businessProcessIds: [], connectorIds: [], connectorConfigurations: [] }),
    deleteApplication: vi.fn(),
    appDraft: null,
    saveApplication: vi.fn(),
    savingApplication: false,
    draftPermissionDenied: false,
    applicationValidationErrors: {},
    clearApplicationSaveError: vi.fn(),
    closeApplication: vi.fn(),
    setApplicationEditing: vi.fn(),
    openTechnicalAccess: vi.fn(),
    technicalAccessDefinition: null,
    toggleRoleStatus: vi.fn(),
    startDeleteRole: vi.fn(),
    togglePermissionStatus: vi.fn(),
    startDeletePermission: vi.fn(),
  } as never);

  const splitContext: SplitLayoutContextType = {
    panelOpen: true,
    setPanelOpen: vi.fn(),
    isMaximized: false,
    setIsMaximized: vi.fn(),
    isNavigatedView: false,
    setIsNavigatedView: vi.fn(),
    isExpanded: false,
    setDetailActions: vi.fn(),
    hasTabs: true,
    detailOpen,
    registerBeforeClose: vi.fn(),
  };

  return <SplitLayoutContext.Provider value={splitContext}>
    <BusinessApplicationDetailWorkspace />
  </SplitLayoutContext.Provider>;
}

it('conserva Conectores después de navegar Responsables → Procesos de negocio → Conectores', async () => {
  const view = render(<MemoryRouter><Harness detailOpen /></MemoryRouter>);

  fireEvent.click(screen.getByRole('tab', { name: 'Responsables' }));
  await waitFor(() => expect(screen.getByRole('tab', { name: 'Responsables' }).getAttribute('aria-selected')).toBe('true'));
  fireEvent.click(screen.getByRole('tab', { name: 'Procesos de negocio' }));
  await waitFor(() => expect(screen.getByRole('tab', { name: 'Procesos de negocio' }).getAttribute('aria-selected')).toBe('true'));
  fireEvent.click(screen.getByRole('tab', { name: 'Conectores' }));
  await waitFor(() => expect(screen.getByRole('tab', { name: 'Conectores' }).getAttribute('aria-selected')).toBe('true'));

  view.rerender(<MemoryRouter><Harness detailOpen={false} /></MemoryRouter>);
  view.rerender(<MemoryRouter><Harness detailOpen /></MemoryRouter>);

  expect(screen.getByRole('tab', { name: 'Conectores' }).getAttribute('aria-selected')).toBe('true');
  expect(screen.getByText('Contenido de Conectores')).toBeTruthy();
});
