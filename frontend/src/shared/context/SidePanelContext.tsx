import {
  createContext,
  useContext,
  useState,
  useEffect,
  useCallback,
  useMemo,
  type ReactNode,
} from "react";
import { useSidebar } from "@/components/ui/sidebar";
import { PanelLeftOpenIcon } from "lucide-react";

export type SidePanelVariant = "unified" | "separated";
export type SidePanelPosition = "left" | "right";

export interface SidePanelConfig {
  content: ReactNode | null;
  variant?: SidePanelVariant;
  widthClass?: string;
  position?: SidePanelPosition;
}

interface SidePanelContextValue {
  /** Configuración del panel derecho (por compatibilidad panelConfig apunta a este) */
  panelConfig: SidePanelConfig | null;
  rightPanelConfig: SidePanelConfig | null;
  /** Configuración del panel izquierdo */
  leftPanelConfig: SidePanelConfig | null;

  isOpen: boolean;
  isRightOpen: boolean;
  isLeftOpen: boolean;

  setSidePanel: (config: SidePanelConfig | null) => void;
  setRightSidePanel: (config: SidePanelConfig | null) => void;
  setLeftSidePanel: (config: SidePanelConfig | null) => void;

  closeSidePanel: () => void;
  closeRightSidePanel: () => void;
  closeLeftSidePanel: () => void;

  toggleSidePanel: () => void;
  toggleRightSidePanel: () => void;
  toggleLeftSidePanel: () => void;
}

const SidePanelContext = createContext<SidePanelContextValue | undefined>(undefined);

export function SidePanelProvider({ children }: { children: ReactNode }) {
  const [rightConfig, setRightConfig] = useState<SidePanelConfig | null>(null);
  const [leftConfig, setLeftConfig] = useState<SidePanelConfig | null>(null);

  const [isRightOpen, setIsRightOpen] = useState(true);
  const [isLeftOpen, setIsLeftOpen] = useState(true);

  // Setters
  const setRightSidePanel = useCallback((config: SidePanelConfig | null) => {
    setRightConfig(config);
    if (config?.content) setIsRightOpen(true);
  }, []);

  const setLeftSidePanel = useCallback((config: SidePanelConfig | null) => {
    setLeftConfig(config);
    if (config?.content) setIsLeftOpen(true);
  }, []);

  // Set default (right)
  const setSidePanel = setRightSidePanel;

  // Closers
  const closeRightSidePanel = useCallback(() => setIsRightOpen(false), []);
  const closeLeftSidePanel = useCallback(() => setIsLeftOpen(false), []);
  const closeSidePanel = closeRightSidePanel;

  // Togglers
  const toggleRightSidePanel = useCallback(() => setIsRightOpen((prev) => !prev), []);
  const toggleLeftSidePanel = useCallback(() => setIsLeftOpen((prev) => !prev), []);
  const toggleSidePanel = toggleRightSidePanel;

  const value = useMemo(
    () => ({
      panelConfig: rightConfig,
      rightPanelConfig: rightConfig,
      leftPanelConfig: leftConfig,

      isOpen: isRightOpen && Boolean(rightConfig?.content),
      isRightOpen: isRightOpen && Boolean(rightConfig?.content),
      isLeftOpen: isLeftOpen && Boolean(leftConfig?.content),

      setSidePanel,
      setRightSidePanel,
      setLeftSidePanel,

      closeSidePanel,
      closeRightSidePanel,
      closeLeftSidePanel,

      toggleSidePanel,
      toggleRightSidePanel,
      toggleLeftSidePanel,
    }),
    [
      rightConfig,
      leftConfig,
      isRightOpen,
      isLeftOpen,
      setSidePanel,
      setRightSidePanel,
      setLeftSidePanel,
      closeSidePanel,
      closeRightSidePanel,
      closeLeftSidePanel,
      toggleSidePanel,
      toggleRightSidePanel,
      toggleLeftSidePanel,
    ]
  );

  return (
    <SidePanelContext.Provider value={value}>
      {children}
    </SidePanelContext.Provider>
  );
}

export function useSidePanel() {
  const context = useContext(SidePanelContext);
  if (!context) {
    throw new Error("useSidePanel must be used within SidePanelProvider");
  }
  return context;
}

export interface SidePanelProps {
  children: ReactNode;
  /** Posición del panel: 'right' (por defecto) o 'left' */
  position?: SidePanelPosition;
  /** Modo de visualización: 'unified' (un solo contenedor unido sin gap) o 'separated' (tarjetas independientes con gap) */
  variant?: SidePanelVariant;
  /** Ancho de clase Tailwind (por defecto 'lg:w-80 xl:w-[360px]') */
  widthClass?: string;
}

/**
 * Componente declarativo para montar un panel lateral (izquierdo o derecho) desde cualquier página
 */
export function SidePanel({
  children,
  position = "right",
  variant = "unified",
  widthClass = "lg:w-80 xl:w-[360px]",
}: SidePanelProps) {
  const { setRightSidePanel, setLeftSidePanel } = useSidePanel();

  useEffect(() => {
    const config: SidePanelConfig = { content: children, variant, widthClass, position };
    if (position === "left") {
      setLeftSidePanel(config);
      return () => setLeftSidePanel(null);
    } else {
      setRightSidePanel(config);
      return () => setRightSidePanel(null);
    }
  }, [position, variant, widthClass, children, setRightSidePanel, setLeftSidePanel]);

  return null;
}

export interface SidePanelContainerProps {
  children: ReactNode;
  className?: string;
  gap?: "sm" | "md" | "lg";
}

/**
 * Contenedor estándar con el espaciado y estructura oficial para el contenido interno de cualquier SidePanel
 */
export function SidePanelContainer({
  children,
  className = "",
  gap = "md",
}: SidePanelContainerProps) {
  const gapClass = gap === "sm" ? "gap-4" : gap === "lg" ? "gap-8" : "gap-6";

  return (
    <div className={`flex flex-col min-h-0 px-3 py-3 lg:px-4  lg:py-4 ${gapClass} ${className}`.trim()}>
      {children}
    </div>
  );
}

export interface SidePanelHeaderProps {
  title?: ReactNode;
  children?: ReactNode;
  actions?: ReactNode;
  className?: string;
  showSidebarTrigger?: boolean;
}

/**
 * Cabecera unificada para paneles laterales con la misma altura, padding y divisor que los Breadcrumbs
 */
export function SidePanelHeader({
  title,
  children,
  actions,
  className = "",
  showSidebarTrigger,
}: SidePanelHeaderProps) {
  let isSidebarCollapsed = false;
  let toggleSidebarFn: (() => void) | undefined;
  try {
    const sidebar = useSidebar();
    isSidebarCollapsed = sidebar.isMobile ? !sidebar.openMobile : !sidebar.open;
    toggleSidebarFn = sidebar.toggleSidebar;
  } catch {
    // Fuera de SidebarProvider
  }

  const sidePanel = useSidePanel();
  const isLeftPanel = Boolean(sidePanel?.leftPanelConfig?.content && sidePanel?.isLeftOpen);
  const shouldShowTrigger = showSidebarTrigger ?? (isLeftPanel && isSidebarCollapsed);

  return (
    <div
      className={`flex border-b px-4 py-2 min-h-[36px] h-[36px] border-soft items-center justify-between gap-2 text-sm font-semibold select-none shrink-0 ${className}`.trim()}
    >
      <div className="flex items-center gap-1.5 min-w-0 overflow-hidden text-primary-color font-semibold text-xs">
        {shouldShowTrigger && toggleSidebarFn && (
          <button
            type="button"
            onClick={toggleSidebarFn}
            title="Abrir menú"
            aria-label="Abrir menú"
            className="mr-0.5 p-0 border-none rounded-none bg-transparent text-secondary-color hover:text-primary-color transition-colors flex items-center justify-center shrink-0 cursor-normal"
          >
            <PanelLeftOpenIcon className="w-3.5 h-3.5" />
          </button>
        )}
        {title || children}
      </div>
      {actions && (
        <div className="flex items-center gap-1.5 shrink-0">
          {actions}
        </div>
      )}
    </div>
  );
}

SidePanel.Header = SidePanelHeader;
SidePanel.Container = SidePanelContainer;

/**
 * Componente de conveniencia para montar específicamente un panel lateral izquierdo
 */
export function LeftSidePanel(props: Omit<SidePanelProps, "position">) {
  return <SidePanel {...props} position="left" />;
}

