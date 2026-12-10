import { NotificationBell } from '@/features/notifications/NotificationBell';
import { NotificationCenterProvider } from '@/features/notifications/NotificationCenterProvider';
import { SidebarInset, SidebarProvider, useSidebar } from '@/components/ui/sidebar';
import { cn } from '@/lib/utils';
import { useCallback, useEffect, useMemo } from 'react';
import { Outlet, useLocation, useNavigate } from 'react-router-dom';
import { DetailViewProvider } from '../shared/context/DetailViewContext';
import { SidePanelProvider, useSidePanel } from '../shared/context/SidePanelContext';
import { Breadcrumbs, BreadcrumbActionsProvider, useBreadcrumbNavigation } from '../shared/ui/Breadcrumbs/Breadcrumbs';
import { Sidebar } from './Sidebar';
import { useSidebarResize } from './useSidebarResize';
import { useResourcePermission } from '@/features/auth/AuthContext';

import { NAVIGATION_GROUPS, visibleNavigationGroups, type MenuGroup, type MenuLink, type MenuSubgroup } from '../config/navigationMenu';

const SIDEBAR_MENU_VERSION = 'iam-enterprise-model';

function normalizeRouterPath(pathname: string) {
  let value = pathname === '/' ? '/' : pathname.replace(/\/$/, '');
  if (value.toLowerCase().startsWith('/sataxis/')) value = value.slice('/SATAxis'.length) || '/';
  if (value.toLowerCase() === '/sataxis') value = '/';
  return value;
}

function activeRoute(pathname: string, search: string, groups: MenuGroup[]) {
  const normalizedPath = normalizeRouterPath(pathname);
  if (normalizedPath === '/notifications') {
    const history: MenuLink = { key: 'notification-history', to: '/notifications', label: 'Historial de notificaciones', icon: 'audit' };
    const group: MenuGroup = { title: 'Notificaciones', icon: 'audit', links: [history] };
    return {
      group,
      link: history,
      subgroup: null,
    };
  }
  const currentParams = new URLSearchParams(search || '');
  let best: { group: MenuGroup; link: MenuLink; subgroup: MenuSubgroup | null; score: number } | null = null;

  for (const group of groups) {
    const items: Array<{ link: MenuLink; subgroup: MenuSubgroup | null }> = group.to
      ? [{ link: { key: group.key ?? 'dashboard', to: group.to, label: group.title, icon: group.icon }, subgroup: null }]
      : (group.links ?? []).flatMap<{ link: MenuLink; subgroup: MenuSubgroup | null }>((item) => 'links' in item
        ? item.links.map((link) => ({ link, subgroup: item }))
        : [{ link: item, subgroup: null }]);

    for (const { link, subgroup } of items) {
      const [rawPath, rawSearch] = link.to.split('?');
      const targetPath = rawPath === '/' ? '/' : rawPath.replace(/\/$/, '');
      const targetParams = new URLSearchParams(rawSearch ?? '');
      const pathMatches = targetPath === '/' ? normalizedPath === '/' : normalizedPath === targetPath || normalizedPath.startsWith(`${targetPath}/`);
      if (!pathMatches) continue;
      let queryMatches = true;
      targetParams.forEach((value, key) => {
        if (currentParams.get(key) !== value) queryMatches = false;
      });
      if (!queryMatches) continue;
      const queryBonus = Array.from(targetParams.keys()).length * 1000;
      const score = targetPath.length + queryBonus;
      if (!best || score > best.score) best = { group, link, subgroup, score };
    }
  }

  return best;
}

function resolvePublicAsset(name: string) {
  const baseHref = document.querySelector('base')?.getAttribute('href');
  if (baseHref) return `${baseHref.endsWith('/') ? baseHref : `${baseHref}/`}${name}`;

  const viteBase = import.meta.env.BASE_URL;
  if (viteBase && viteBase !== './' && viteBase !== '/') return `${viteBase.endsWith('/') ? viteBase : `${viteBase}/`}${name}`;

  const firstSegment = window.location.pathname.split('/').filter(Boolean)[0];
  const appBase = firstSegment?.toLowerCase() === 'sataxis' ? `/${firstSegment}/` : '/';
  return `${appBase}${name}`;
}

function MainLayoutContent() {
  const location = useLocation();
  const navigate = useNavigate();
  const { open, openMobile, setOpen, isMobile } = useSidebar();
  const sidebarCollapsed = isMobile ? !openMobile : !open;

  const handleCollapse = useCallback(() => {
    setOpen(false);
  }, [setOpen]);

  const {
    width: sidebarWidth,
    isDragging: isSidebarResizing,
    handlePointerDown: handleSidebarResizeStart,
  } = useSidebarResize({
    storageKey: 'sataxis_sidebar_width',
    defaultWidth: 248,
    minWidth: 80,
    maxWidth: 420,
    collapseThreshold: 80,
    isCollapsed: sidebarCollapsed,
    onCollapse: handleCollapse,
  });

  const canReadPositions = useResourcePermission('Position.Read');
  const canReadUnitTypes = useResourcePermission('OrganizationUnitType.Read');
  const canReadCompany = useResourcePermission('Company.Read');
  const canReadBusinessProcesses = useResourcePermission('BusinessProcess.Read');
  const canReadCostCenters = useResourcePermission('CostCenter.Read');
  const canReadUnits = useResourcePermission('OrganizationUnit.Read');
  const canReadLaborRoles = useResourcePermission('LaborRole.Read');
  const canReadPersons = useResourcePermission('Person.Read');
  const canReadTribes = useResourcePermission('AgileTribe.Read');
  const canReadSquads = useResourcePermission('AgileSquad.Read');
  const canReadChapters = useResourcePermission('AgileChapter.Read');
  const canReadGuilds = useResourcePermission('AgileGuild.Read');
  const canReadAgileRoles = useResourcePermission('AgileRole.Read');
  const canReadAccounts = useResourcePermission('Account.Read');
  const canReadApplications = useResourcePermission('BusinessApplication.Read');
  const canReadConnectors = useResourcePermission('Connector.Read');
  const canReadConnections = useResourcePermission('TechnicalConnection.Read');
  const canReadPlatforms = useResourcePermission('TechnicalPlatform.Read');
  const canReadTechnicalRoles = useResourcePermission('TechnicalRole.Read');
  const canReadTechnicalPermissions = useResourcePermission('TechnicalPermission.Read');
  const canReadChangePolicies = useResourcePermission('ActionGovernancePolicy.Read');
  const canReadAccessPolicies = useResourcePermission('AccessGovernancePolicy.Read');
  const canReadChangeTasks = useResourcePermission('ChangeTask.Read');
  const canReadDeviations = useResourcePermission('AccessDeviation.Read');
  const canReadExceptions = useResourcePermission('AccessPolicyException.Read');
  const canReadWorker = useResourcePermission('Worker.Read');
  const canReadWorkerLogs = useResourcePermission('Worker.ReadLogs');
  const canReadWorkerSettings = useResourcePermission('Worker.ReadSettings');
  const canReadCertification = useResourcePermission('CertificationCampaign.Read');
  const canReadCertificationRuns = useResourcePermission('CertificationCampaignRun.Read');
  const canReadConfiguration = useResourcePermission('Configuration.Read');
  const canReadSysUsers = useResourcePermission('SysUser.Read');
  const canReadSysGroups = useResourcePermission('SysGroup.Read');
  const canReadSysRoles = useResourcePermission('SysRole.Read');
  const canReadReports = useResourcePermission('ReportCenter.Read');
  const canReadReportRuns = useResourcePermission('ReportRun.Read');
  const menuGroups = useMemo(() => visibleNavigationGroups({
    positions: canReadPositions,
    'organization-unit-types': canReadUnitTypes,
    companies: canReadCompany,
    'business-processes': canReadBusinessProcesses,
    'cost-centers': canReadCostCenters,
    'org-units': canReadUnits,
    'org-tree': canReadUnits,
    'labor-roles': canReadLaborRoles,
    persons: canReadPersons,
    'agile-overview': canReadTribes && canReadSquads && canReadChapters && canReadGuilds,
    'agile-tribes': canReadTribes,
    'agile-squads': canReadSquads,
    'agile-chapters': canReadChapters,
    'agile-guilds': canReadGuilds,
    'agile-roles': canReadAgileRoles,
    'agile-role-configurations': canReadAgileRoles,
    accounts: canReadAccounts,
    'business-applications': canReadApplications,
    connectors: canReadConnectors,
    'technical-connections': canReadConnections,
    'technical-platforms': canReadPlatforms,
    'technical-roles': canReadTechnicalRoles,
    'technical-permissions': canReadTechnicalPermissions,
    'access-approval-policy': canReadChangePolicies,
    'access-governance-policies': canReadAccessPolicies,
    'access-change-tasks': canReadChangeTasks,
    deviations: canReadDeviations || canReadExceptions,
    'worker-operations': canReadWorker,
    'worker-logs': canReadWorker && canReadWorkerLogs,
    'certification-process': canReadCertification,
    'certification-campaigns': canReadCertificationRuns,
    'worker-config': canReadConfiguration && canReadWorker && canReadWorkerSettings,
    reports: canReadReports,
    'report-executions': canReadReportRuns,
    'access-settings': canReadConfiguration,
    directory: canReadConfiguration,
    'process-accounts': canReadConfiguration,
    'notification-settings': canReadConfiguration,
    'mail-templates': canReadConfiguration,
    'demo-data': canReadConfiguration,
    'governance-settings': canReadConfiguration,
    users: canReadSysUsers,
    'system-groups': canReadSysGroups,
    'internal-roles': canReadSysRoles,
    'lab-split': true,
    'lab-drawer': true,
    'lab-home': true,
    'lab-dimensions': true,
  }), [canReadPositions, canReadUnitTypes, canReadCompany, canReadBusinessProcesses, canReadCostCenters,
    canReadUnits, canReadLaborRoles, canReadPersons, canReadTribes, canReadSquads, canReadChapters,
    canReadGuilds, canReadAgileRoles, canReadAccounts, canReadApplications, canReadConnectors, canReadConnections,
    canReadPlatforms, canReadTechnicalRoles, canReadTechnicalPermissions, canReadChangePolicies, canReadAccessPolicies,
    canReadChangeTasks, canReadDeviations, canReadExceptions, canReadWorker, canReadWorkerLogs, canReadWorkerSettings,
    canReadCertification, canReadCertificationRuns,
    canReadReports, canReadReportRuns, canReadConfiguration, canReadSysUsers, canReadSysGroups, canReadSysRoles]);
  const visibleRoute = useMemo(() => activeRoute(location.pathname, location.search, menuGroups), [location.pathname, location.search, menuGroups]);
  const route = useMemo(() => activeRoute(location.pathname, location.search, NAVIGATION_GROUPS), [location.pathname, location.search]);
  const current = visibleRoute?.link.to === route?.link.to ? visibleRoute : null;
  const pageLabel = route?.link.label
    ?? (normalizeRouterPath(location.pathname).split('/')[1] === 'responsibles' ? 'Responsables' : 'SATAxis');
  const breadcrumbNavigation = useBreadcrumbNavigation();
  const setBreadcrumbItems = breadcrumbNavigation?.setItems;
  const onBreadcrumbBack = breadcrumbNavigation?.onBack ?? undefined;
  const activeBreadcrumbTitle: string | undefined =
    breadcrumbNavigation?.title || (location.state as { breadcrumbTitle?: string } | null)?.breadcrumbTitle;
  const {
    rightPanelConfig,
    leftPanelConfig,
    isRightOpen,
    isLeftOpen,
  } = useSidePanel();

  const rightSidePanelContent = rightPanelConfig?.content;
  const leftSidePanelContent = leftPanelConfig?.content;

  const isSeparated = rightPanelConfig?.variant === "separated" || leftPanelConfig?.variant === "separated";
  const rightWidthClass = rightPanelConfig?.widthClass ?? "lg:w-80 xl:w-[360px]";
  const leftWidthClass = leftPanelConfig?.widthClass ?? "lg:w-80 xl:w-[360px]";

  const breadcrumbItems = useMemo(() => {
    if (!current) return [{ label: pageLabel }];

    const state = location.state as {
      breadcrumbItems?: Array<{ label: string; url?: string }>;
      breadcrumbTitle?: string;
    } | null;

    // Si el state trae un array explícito de breadcrumb items (ruta de detalle)
    if (state?.breadcrumbItems?.length) {
      return state.breadcrumbItems.map((item, index, arr) => ({
        label: item.label,
        onClick: item.url && index < arr.length - 1
          ? (onBreadcrumbBack || (() => navigate(item.url!)))
          : undefined,
      }));
    }

    // Comportamiento normal basado en menú
    const handlePageClick = onBreadcrumbBack
      ? onBreadcrumbBack
      : () => navigate(current.link.to);

    const items: Array<{ label: string; onClick?: () => void }> = [];
    if (current.group.title === current.link.label) {
      items.push({ label: current.group.title, onClick: handlePageClick });
    } else {
      const firstGroupItem = current.group.links?.[0];
      const firstGroupLink = firstGroupItem && 'links' in firstGroupItem ? firstGroupItem.links[0] : firstGroupItem;
      items.push({ label: current.group.title, onClick: () => navigate(firstGroupLink?.to ?? current.link.to) });
      if (current.subgroup) {
        const subgroup = current.subgroup;
        items.push({ label: subgroup.label, onClick: () => navigate(subgroup.links[0].to) });
      }
      items.push({ label: current.link.label, onClick: handlePageClick });
    }

    if (activeBreadcrumbTitle) {
      const segments = activeBreadcrumbTitle.split(' / ').map((s) => s.trim()).filter(Boolean);
      for (const segment of segments) {
        items.push({ label: segment });
      }
    }

    return items;
  }, [current, pageLabel, location.state, navigate, onBreadcrumbBack, activeBreadcrumbTitle]);

  useEffect(() => {
    window.dispatchEvent(new Event('resize'));
    const timer = setTimeout(() => {
      window.dispatchEvent(new Event('resize'));
    }, 210);
    return () => clearTimeout(timer);
  }, [sidebarCollapsed]);

  useEffect(() => {
    window.scrollTo({ top: 0, left: 0, behavior: 'auto' });
    document.querySelector('.unifiedContent')?.scrollTo?.({ top: 0, left: 0, behavior: 'auto' });
  }, [location.pathname, location.search]);

  useEffect(() => {
    document.title = pageLabel === 'SATAxis' ? pageLabel : `SATAxis - ${pageLabel}`;
  }, [pageLabel]);

  useEffect(() => {
    setBreadcrumbItems?.(breadcrumbItems);
  }, [breadcrumbItems, setBreadcrumbItems]);

  const publicAsset = resolvePublicAsset;

  return (
    <div
      className={`shell enterpriseShell unifiedShell ${sidebarCollapsed ? 'sidebarCollapsed' : ''} ${isSidebarResizing ? 'isResizing' : ''}`}
      data-sidebar-collapsed={sidebarCollapsed ? 'true' : 'false'}
      data-menu-version={SIDEBAR_MENU_VERSION}
      style={{
        '--sidebar-width-expanded': `${sidebarWidth}px`,
      } as React.CSSProperties}
    >
      <Sidebar
        menuGroups={menuGroups}
        currentGroupTitle={current?.group.title ?? ''}
        currentLinkTo={current?.link.to ?? ''}
        publicAsset={publicAsset}
        autoCloseOtherGroups={false}
        onResizeStart={handleSidebarResizeStart}
        isResizing={isSidebarResizing}
      />
      <SidebarInset className="h-screen overflow-hidden flex flex-col">
        {isSeparated ? (
          <div className="w-full h-full min-h-0 flex flex-col md:flex-row overflow-hidden sataxis-custom-scrollbar">
            {/* Breadcrumb Móvil (visible solo en < md, arriba de todo) */}
            {(!isLeftOpen || !leftSidePanelContent || Boolean(activeBreadcrumbTitle)) && (
              <div className="block md:hidden shrink-0 m-0 rounded-none border-b border-soft bg-main-container">
                <Breadcrumbs items={breadcrumbItems} />
              </div>
            )}

            {/* 1. Panel Lateral Izquierdo */}
            {isLeftOpen && leftSidePanelContent && (
              <aside className={cn(
                "order-1 md:order-1 m-0 border-0 rounded-none md:m-2 md:my-2 md:ml-2 md:mr-1 w-full flex-1 min-h-0 md:flex-none md:rounded-[17px] md:border border-soft bg-main-container flex flex-col overflow-hidden animate-in slide-in-from-top md:slide-in-from-left duration-200",
                !isMobile && "squircle",
                leftWidthClass
              )}>
                {leftSidePanelContent}
              </aside>
            )}

            {/* 2. Área Principal */}
            <section className={cn(
              "order-2 md:order-2 m-0 border-0 rounded-none md:m-2 md:my-2 md:rounded-[17px] md:border border-soft bg-main-container min-w-0 w-auto flex-1 min-h-0 flex flex-col overflow-hidden",
              !isMobile && "squircle",
              isLeftOpen && leftSidePanelContent ? "md:ml-1" : "md:ml-2",
              isRightOpen && rightSidePanelContent ? "md:mr-1" : "md:mr-2",
              (isLeftOpen && leftSidePanelContent && !activeBreadcrumbTitle) && "hidden md:flex"
            )}>
              {/* Breadcrumb Desktop (visible solo en md+: dentro de la columna central) */}
              <div className="hidden md:block shrink-0">
                <Breadcrumbs items={breadcrumbItems} />
              </div>
              <div className="w-full flex-1 min-h-0 overflow-y-auto sataxis-custom-scrollbar flex flex-col">
                <Outlet />
              </div>
            </section>

            {/* 3. Panel Lateral Derecho */}
            {isRightOpen && rightSidePanelContent && (
              <aside className={cn(
                "order-3 md:order-3 m-0 border-0 rounded-none md:m-2 md:my-2 md:mr-2 md:ml-1 w-auto shrink-0 flex-none md:rounded-[17px] md:border border-soft bg-main-container flex flex-col overflow-visible md:min-h-0 md:overflow-y-auto sataxis-custom-scrollbar animate-in slide-in-from-bottom md:slide-in-from-right duration-200",
                !isMobile && "squircle",
                rightWidthClass
              )}>
                {rightSidePanelContent}
              </aside>
            )}
          </div>
        ) : (
          <div className={cn(
            "m-0 border-0 rounded-none md:m-2 md:ml-0 md:rounded-[17px] md:border border-soft bg-main-container min-w-0 flex-1 flex flex-col md:flex-row min-h-0 overflow-hidden sataxis-custom-scrollbar",
            !isMobile && "squircle"
          )}>
            {/* Breadcrumb Móvil (visible solo en < md, arriba de todo dentro del contenedor  ) */}
            {(!isLeftOpen || !leftSidePanelContent || Boolean(activeBreadcrumbTitle)) && (
              <div className={cn("block md:hidden shrink-0",
                leftSidePanelContent && "border-b border-soft")}>
                <Breadcrumbs items={breadcrumbItems} />
              </div>
            )}

            {/* 1. Panel Lateral Izquierdo (con su propia columna y border-r en desktop/tablet) */}
            {isLeftOpen && leftSidePanelContent && (
              <aside className={cn(
                "order-1 md:order-1 w-full flex-1 min-h-0 md:flex-none border-b md:border-b-0 md:border-r border-soft flex flex-col overflow-hidden sataxis-custom-scrollbar animate-in slide-in-from-top md:slide-in-from-left duration-200",
                leftWidthClass
              )}>
                {leftSidePanelContent}
              </aside>
            )}

            {/* 2. Área Principal */}
            <section className={cn(
              "order-2 md:order-2 min-w-0 w-full flex-1 min-h-0 flex flex-col overflow-hidden",
              (isLeftOpen && leftSidePanelContent && !activeBreadcrumbTitle) && "hidden md:flex"
            )}>
              {/* Breadcrumb Desktop (visible solo en md+: cortando solo en la columna central) */}
              <div className="hidden md:block shrink-0">
                <Breadcrumbs items={breadcrumbItems} />
              </div>
              <div className="w-full flex-1 min-h-0 overflow-y-auto sataxis-custom-scrollbar flex flex-col">
                <Outlet />
              </div>
            </section>

            {/* 3. Panel Lateral Derecho (con su propia columna y border-l en desktop/tablet) */}
            {isRightOpen && rightSidePanelContent && (
              <aside className={cn(
                "order-3 md:order-3 w-full shrink-0 flex-none border-t md:border-t-0 md:border-l border-soft flex flex-col overflow-visible md:min-h-0 md:overflow-y-auto sataxis-custom-scrollbar animate-in slide-in-from-bottom md:slide-in-from-right duration-200",
                rightWidthClass
              )}>
                {rightSidePanelContent}
              </aside>
            )}
          </div>
        )}
      </SidebarInset>
    </div>
  );
}

export function MainLayout() {
  return (
    <SidebarProvider>
      <SidePanelProvider>
        <BreadcrumbActionsProvider globalActions={<NotificationBell />}>
          <DetailViewProvider>
            <NotificationCenterProvider><MainLayoutContent /></NotificationCenterProvider>
          </DetailViewProvider>
        </BreadcrumbActionsProvider>
      </SidePanelProvider>
    </SidebarProvider>
  );
}
