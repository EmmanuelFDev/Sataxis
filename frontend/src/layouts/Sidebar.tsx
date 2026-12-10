import {
  Sidebar as ShadcnSidebar,
  SidebarContent,
  SidebarFooter,
  SidebarRail,
  useSidebar,
} from '@/components/ui/sidebar';
import { useAuth } from '@/features/auth/AuthContext';
import { LoginBrand } from '@/features/login/components/LoginBrand';
import { ScrollMask } from '@/shared/ui/ScrollMask';
import { WorkerIcon } from '@/shared/ui/WorkerPill';
import {
  AlertTriangle,
  AppWindow,
  Bell,
  Boxes,
  BriefcaseBusiness,
  Building,
  Building2,
  CalendarCheck,
  ChartNoAxesCombined,
  ClipboardCheck,
  ClipboardList,
  Database,
  FileCheck,
  FileSpreadsheet,
  GitBranch,
  GitPullRequest,
  Home,
  KeyRound,
  Landmark,
  Layers,
  LayoutDashboard,
  Link2,
  Mail,
  Network,
  PanelLeftClose as PanelLeftCloseIcon,
  PanelLeftOpen as PanelLeftOpenIcon,
  PlayCircle,
  Plug,
  RotateCcw,
  Scale,
  ScrollText,
  Search,
  Server,
  Settings,
  Shield,
  ShieldAlert,
  ShieldCheck,
  Target,
  UserCog,
  UserRound,
  Users,
  Workflow,
  type LucideIcon
} from 'lucide-react';
import { useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { useNavigate } from 'react-router-dom';
import type { IconName, MenuGroup, MenuSubgroup } from '@/config/navigationMenu';
import './Sidebar.css';
import { SidebarAccordionItem, SidebarRow } from './SidebarAccordionItem';
import { SidebarCommandSearch, type SidebarCommandItem } from './SidebarCommandSearch';
import { SidebarUserMenu } from './SidebarUserMenu';

export type { IconName, MenuGroup } from '@/config/navigationMenu';

const iconRegistry: Record<IconName, LucideIcon> = {
  home: Home,
  company: Building2,
  costCenter: Landmark,
  orgTree: Network,
  orgUnit: Building,
  orgUnitType: Layers,
  users: Users,
  person: UserRound,
  position: BriefcaseBusiness,
  role: Shield,
  account: KeyRound,
  agileOverview: LayoutDashboard,
  tribe: GitBranch,
  squad: Boxes,
  chapter: Layers,
  guild: GitPullRequest,
  agileRole: UserCog,
  assignment: Workflow,
  expected: Target,
  risk: ShieldAlert,
  technicalPlatform: Server,
  technicalConnection: Link2,
  permission: ShieldCheck,
  database: Database,
  workflow: Workflow,
  target: Target,
  application: AppWindow,
  connector: Plug,
  function: FileSpreadsheet,
  group: Boxes,
  matrix: FileSpreadsheet,
  import: FileCheck,
  certification: ShieldCheck,
  run: PlayCircle,
  schedule: CalendarCheck,
  campaign: ClipboardCheck,
  deviation: AlertTriangle,
  remediation: RotateCcw,
  exception: ShieldAlert,
  evidence: FileCheck,
  report: ChartNoAxesCombined,
  audit: ScrollText,
  settings: Settings,
  worker: WorkerIcon,
  security: ShieldCheck,
  processAccounts: UserCog,
  notifications: Bell,
  mailTemplates: Mail,
  governance: Scale,
  changeTasks: ClipboardList,
  governancePolicies: Shield,
  changeGovernance: FileCheck,
  accessGovernance: KeyRound,
};

export function MenuIcon({ name, className = '', size = 16 }: { name: IconName; className?: string; size?: number }) {
  const Icon = iconRegistry[name] ?? Target;
  return <Icon className={className} width={size} height={size} strokeWidth={2} aria-hidden="true" />;
}

export interface SidebarProps {
  menuGroups: MenuGroup[];
  currentGroupTitle: string;
  currentLinkTo: string;
  publicAsset: (name: string) => string;
  autoCloseOtherGroups?: boolean;
  /** Si es true muestra una línea guía vertical sutil tipo Tailwind a la izquierda del subnivel */
  showGuideLine?: boolean;
  onResizeStart?: (event: React.PointerEvent<HTMLDivElement>) => void;
  isResizing?: boolean;
}

export function Sidebar({
  menuGroups,
  currentGroupTitle,
  currentLinkTo,
  autoCloseOtherGroups = false,
  showGuideLine = true,
  onResizeStart,
  isResizing = false,
}: SidebarProps) {
  const { open, openMobile, setOpen, isMobile, toggleSidebar } = useSidebar();
  const { currentSysUser, logout } = useAuth();
  const navigate = useNavigate();
  const sidebarCollapsed = isMobile ? !openMobile : !open;
  const [commandOpen, setCommandOpen] = useState(false);
  const navScrollRef = useRef<HTMLDivElement | null>(null);
  const pendingNavScrollTop = useRef<number>(0);
  const lastClosedTimeRef = useRef<number>(0);

  const handleToggle = () => {
    lastClosedTimeRef.current = Date.now();
    toggleSidebar();
  };

  const [openGroupTitles, setOpenGroupTitles] = useState<string[]>(() => [currentGroupTitle]);
  const [openSubgroupKeys, setOpenSubgroupKeys] = useState<string[]>(() => menuGroups.flatMap((group) =>
    (group.links ?? []).filter((item): item is MenuSubgroup => 'links' in item && item.links.some((link) => link.to === currentLinkTo))
      .map((item) => item.key)));

  const commandItems = useMemo<SidebarCommandItem[]>(
    () => menuGroups.flatMap((group) => {
      if (group.to) {
        return [{
          id: group.to,
          label: group.title,
          groupLabel: 'Navegación',
          sidebarGroupTitle: group.title,
          to: group.to,
          icon: <MenuIcon name={group.icon} size={14} />,
        }];
      }

      return (group.links ?? []).flatMap((item) => {
        if ('links' in item) {
          return item.links.map((link) => ({
            id: link.to,
            label: link.label,
            groupLabel: `${group.title} · ${item.label}`,
            sidebarGroupTitle: group.title,
            to: link.to,
            icon: <MenuIcon name={link.icon} size={14} />,
          }));
        }

        return [{
          id: item.to,
          label: item.label,
          groupLabel: group.title,
          sidebarGroupTitle: group.title,
          to: item.to,
          icon: <MenuIcon name={item.icon} size={14} />,
        }];
      });
    }),
    [menuGroups]
  );
  // Keep current active group open when navigating
  useEffect(() => {
    if (sidebarCollapsed) return;
    setOpenGroupTitles((currentTitles) => {
      if (currentTitles.includes(currentGroupTitle)) return currentTitles;
      return autoCloseOtherGroups
        ? [currentGroupTitle]
        : [...currentTitles, currentGroupTitle];
    });
  }, [currentGroupTitle, sidebarCollapsed, autoCloseOtherGroups]);

  useEffect(() => {
    const activeSubgroup = menuGroups.flatMap((group) => group.links ?? [])
      .find((item): item is MenuSubgroup => 'links' in item && item.links.some((link) => link.to === currentLinkTo));
    if (activeSubgroup) {
      setOpenSubgroupKeys((keys) => keys.includes(activeSubgroup.key) ? keys : [...keys, activeSubgroup.key]);
    }
  }, [currentLinkTo, menuGroups]);

  function rememberMenuPosition() {
    pendingNavScrollTop.current = navScrollRef.current?.scrollTop ?? 0;
  }

  useLayoutEffect(() => {
    if (navScrollRef.current && pendingNavScrollTop.current > 0) {
      navScrollRef.current.scrollTop = pendingNavScrollTop.current;
    }
  }, [openGroupTitles]);

  function toggleGroup(group: MenuGroup) {
    rememberMenuPosition();
    setOpenGroupTitles((currentTitles) => {
      const isOpen = currentTitles.includes(group.title);
      if (isOpen) {
        return currentTitles.filter((t) => t !== group.title);
      }
      return autoCloseOtherGroups ? [group.title] : [...currentTitles, group.title];
    });
  }

  function toggleSubgroup(subgroup: MenuSubgroup) {
    rememberMenuPosition();
    setOpenSubgroupKeys((keys) => keys.includes(subgroup.key)
      ? keys.filter((key) => key !== subgroup.key)
      : [...keys, subgroup.key]);
  }

  function keepMenuPosition(group: MenuGroup, subgroup?: MenuSubgroup) {
    rememberMenuPosition();
    if (subgroup) setOpenSubgroupKeys((keys) => keys.includes(subgroup.key) ? keys : [...keys, subgroup.key]);
    setOpenGroupTitles((currentTitles) => {
      if (autoCloseOtherGroups) {
        return [group.title];
      }
      return currentTitles.includes(group.title)
        ? currentTitles
        : [...currentTitles, group.title];
    });
  }

  function handleCommandSelect(item: SidebarCommandItem) {
    const group = menuGroups.find((candidate) => candidate.title === item.sidebarGroupTitle);
    if (group) {
      keepMenuPosition(group);
    }
    setCommandOpen(false);
    navigate(item.to);
  }

  return (
    <>
      {sidebarCollapsed && !isMobile && (
        <div
          className="sidebarEdgeHoverZone"
          onMouseEnter={() => {
            if (Date.now() - lastClosedTimeRef.current < 600) return;
            setOpen(true);
          }}
          title="Pasar el cursor para abrir menú"
          aria-label="Abrir menú"
        />
      )}
      <ShadcnSidebar
        collapsible="offcanvas"
        className={`sidebarContainer ${sidebarCollapsed ? 'collapsed' : 'expanded'}`}
        aria-label="Menú de navegación"
      >
        {/* Navigation List & Header Container */}
        <SidebarContent className="sidebarNavList flex flex-col gap-2 p-4 pt-0 pr-0 overflow-hidden flex-1 min-h-0">
          {/* Fixed Brand Header & Search */}
          <div className="flex flex-col gap-1.5 shrink-0 pr-2">
            <SidebarRow
              className='noHover cursor-default flex pb-0px-4 py-2 min-h-[36px] h-[36px] border-soft items-center justify-between gap-2 text-sm font-semibold select-none shrink-0'
              disableHover={true}
              icon={<LoginBrand iconClassName="size-6" />}
              rightAccessory={
                <button
                  type="button"
                  onClick={handleToggle}
                  title={sidebarCollapsed ? 'Expandir menú' : 'Colapsar menú'}
                  aria-label={sidebarCollapsed ? 'Expandir menú' : 'Colapsar menú'}
                  className="bg-transparent p-0.5 border-none text-zinc-500 hover:text-zinc-900 transition-colors cursor-normal"
                >
                  {sidebarCollapsed ? (
                    <PanelLeftOpenIcon className="w-4 h-4" />
                  ) : (
                    <PanelLeftCloseIcon className="w-4 h-4" />
                  )}
                </button>
              }
            />

            {/* Search Bar */}
            <div className="sidebarSearchWrapper px-0 py-0">
              <SidebarRow
                icon={<Search size={14} className="shrink-0 text-zinc-500 opacity-80" />}
                label="Buscar en el menú"
                onClick={() => setCommandOpen(true)}
              >
                <span className="flex h-5 w-full items-center p-0 text-left text-[13px] font-medium leading-none text-zinc-400">
                  Buscar...
                </span>
              </SidebarRow>
            </div>
          </div>

          {/* Scrollable Navigation List with thin accessible scrollbar */}
          <ScrollMask
            direction="vertical"
            fadeEdges="none"
            dynamic={true}
            hideScrollbar={false}
            containerRef={navScrollRef}
            className="sidebarNavScroll flex-1 min-h-0 w-full"
            contentClassName="flex flex-col gap-2 pb-2 pr-1"
          >
            <nav aria-label="Menú principal" className="flex flex-col gap-2">
              {menuGroups.map((group) => {
                const isActiveGroup = group.title === currentGroupTitle;
                const isOpen = openGroupTitles.includes(group.title);

                return (
                  <SidebarAccordionItem
                    key={group.title}
                    group={group}
                    isActiveGroup={isActiveGroup}
                    isOpen={isOpen}
                    currentLinkTo={currentLinkTo}
                    openSubgroupKeys={openSubgroupKeys}
                    menuSearchActive={false}
                    toggleGroup={toggleGroup}
                    toggleSubgroup={toggleSubgroup}
                    keepMenuPosition={keepMenuPosition}
                    showGuideLine={showGuideLine}
                  />
                );
              })}
            </nav>
          </ScrollMask>
        </SidebarContent>

        <SidebarFooter className="sidebarFooter border-t border-zinc-200/80 p-2.5 bg-transparent">
          <SidebarUserMenu name={currentSysUser?.displayName?.trim() || currentSysUser?.username || 'Usuario'}
            email={currentSysUser?.email ?? undefined} logout={logout} />
        </SidebarFooter>

        <SidebarRail />
        {!sidebarCollapsed && !isMobile && onResizeStart && (
          <div
            className={`sidebarResizeHandle ${isResizing ? 'isDragging' : ''}`}
            onPointerDown={onResizeStart}
            role="separator"
            aria-orientation="vertical"
            aria-label="Redimensionar menú lateral"
            title="Arrastrar para redimensionar"
          >
            <div className="sidebarResizeLine" />
          </div>
        )}
      </ShadcnSidebar>
      <SidebarCommandSearch
        open={commandOpen}
        onOpenChange={setCommandOpen}
        items={commandItems}
        onSelect={handleCommandSelect}
      />
    </>
  );
}

export default Sidebar;
