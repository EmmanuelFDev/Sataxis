import {
  Children,
  isValidElement,
  useCallback,
  useContext,
  useLayoutEffect,
  useRef,
  useState,
  type ReactElement,
  type ReactNode,
} from "react";
import { CarouselOverflow } from "../CarouselOverflow";
import { cn } from "@/lib/utils";
import { Loader2 } from "lucide-react";
import { SplitLayoutContext } from "@/shared/ui/SplitLayout/SplitLayoutContext";
import { ScrollMask, type ScrollMaskProps } from "@/shared/ui/ScrollMask";
import {
  useTabErrorNavigation,
  type TabErrorFields,
} from "./useTabErrorNavigation";

export type TabsScrollMaskOptions = Pick<
  ScrollMaskProps,
  'fadeEdges' | 'fadeSize' | 'dynamic' | 'hideScrollbar' | 'overscroll'
>;

export interface TabProps<Value extends string = string> {
  name: Value;
  label: ReactNode;
  count?: number;
  countTone?: 'neutral' | 'accent' | 'danger';
  icon?: React.ComponentType<{ className?: string }> | ReactNode;
  children: ReactNode;
  disabled?: boolean;
  hidden?: boolean;
  title?: string;
  loading?: boolean;
  className?: string;
  activeClassName?: string;
  /** Tables and other full-bleed content opt out of the canonical detail padding. */
  contentLayout?: 'default' | 'edge-to-edge';
}

export function Tab<Value extends string>(_props: TabProps<Value>) {
  return null;
}

export interface TabsProps<Value extends string = string> {
  children: ReactNode;
  value?: Value;
  defaultValue?: Value;
  onValueChange?: (value: Value) => void;
  className?: string;
  headerClassName?: string;
  tabClassName?: string;
  contentClassName?: string;
  activeTabClassName?: string;
  ariaLabel?: string;
  alwaysShowHeader?: boolean;
  resetOnOpen?: boolean;
  scrollMask?: boolean | TabsScrollMaskOptions;
  validationErrors?: Readonly<Record<string, unknown>>;
  errorFieldsByTab?: TabErrorFields<Value>;
  headerRightSlot?: ReactNode;
  /** Enables the canonical detail layout. Prefer DrawerTabs for drawer surfaces. */
  variant?: 'default' | 'detail';
}

function renderTabIcon(icon?: React.ComponentType<{ className?: string }> | ReactNode) {
  if (!icon) return null;
  if (isValidElement(icon)) return icon;
  const IconComponent = icon as React.ComponentType<{ className?: string }>;
  return <IconComponent className="w-4 h-4 shrink-0" />;
}

function renderTabCount(count: number | undefined, tone: NonNullable<TabProps['countTone']> = 'neutral') {
  if (count === undefined || count <= 0) return null;
  return <span
    aria-hidden="true"
    className={cn(
      'tab-count-badge inline-flex h-4 min-w-4 shrink-0 items-center justify-center rounded-[0.3rem] px-1 text-[0.625rem] font-semibold leading-none tabular-nums',
      tone === 'accent' && 'bg-[var(--notification-indicator-color)] text-white',
      tone === 'danger' && 'bg-[var(--danger)] text-white',
      tone === 'neutral' && 'bg-zinc-100 text-secondary-color',
    )}
  >{count}</span>;
}

export function Tabs<Value extends string>({
  children,
  value,
  defaultValue,
  onValueChange,
  className = "",
  headerClassName = "",
  contentClassName = "",
  tabClassName = "",
  activeTabClassName = "",
  ariaLabel = "Secciones",
  alwaysShowHeader = false,
  resetOnOpen = true,
  scrollMask = false,
  validationErrors,
  errorFieldsByTab,
  headerRightSlot,
  variant = 'default',
}: TabsProps<Value>) {
  const splitLayout = useContext(SplitLayoutContext);
  const isSplitLayoutTabs = Boolean(splitLayout?.hasTabs);
  const isDetailLayout = variant === 'detail' || isSplitLayoutTabs;
  const hasDrawerSurface = variant === 'detail';
  const contentManagesOverflow = contentClassName
    .split(/\s+/)
    .some((className) => className === 'overflow-hidden' || className.startsWith('overflow-y-'));
  const pageOwnsScroll = (splitLayout?.isNavigatedView ?? false) && !contentManagesOverflow;
  const tabs = Children.toArray(children).filter(
    (child): child is ReactElement<TabProps<Value>> =>
      isValidElement<TabProps<Value>>(child) && child.type === Tab,
  );
  const visibleTabs = tabs.filter((tab) => !tab.props.hidden);
  const availableTabs = visibleTabs.filter((tab) => !tab.props.disabled);
  const firstAvailable = availableTabs[0]?.props.name;
  const detailOpen = isDetailLayout && (splitLayout?.detailOpen ?? true);
  const wasOpen = useRef(false);
  const openingDetail = resetOnOpen && detailOpen && !wasOpen.current;

  const [internalValue, setInternalValue] = useState<Value | undefined>(
    defaultValue ?? firstAvailable,
  );
  const requestedValue = openingDetail ? firstAvailable : value ?? internalValue;
  const activeTab = availableTabs.find((tab) => tab.props.name === requestedValue) ?? availableTabs[0];
  const activeValue = activeTab?.props.name;
  const activeContentOwnsOverflow = activeTab?.props.contentLayout === 'edge-to-edge';
  const classes = cn("segmentedTabs flex-row items-center");
  const headerMargin = className
    .split(/\s+/)
    .filter((c) => /^-?m[by]?-/.test(c) || c === 'mb-0' || c === 'my-0' || c === 'm-0');
  const effectiveHeaderClassName = isDetailLayout
    ? headerClassName.split(/\s+/).filter(className => !/^!?px-/.test(className)).join(' ')
    : headerClassName;
  const scrollMaskOptions = typeof scrollMask === 'object' ? scrollMask : {};
  const useScrollMask = Boolean(scrollMask) && !pageOwnsScroll;
  const activeTabContent = isDetailLayout ? (
    <div className={cn(
      "flex flex-col",
      activeTab?.props.contentLayout === 'edge-to-edge' ? 'p-0' : 'p-4',
      !pageOwnsScroll && "flex-1 min-h-0",
      tabClassName,
    )}>
      {activeTab?.props.children}
    </div>
  ) : (
    activeTab?.props.children
  );

  const changeActiveValue = useCallback((nextValue: Value) => {
    if (value === undefined) setInternalValue(nextValue);
    onValueChange?.(nextValue);
  }, [onValueChange, value]);

  useLayoutEffect(() => {
    // Sólo al abrir: expandir, guardar o activar edición conserva la pestaña actual.
    if (resetOnOpen && detailOpen && !wasOpen.current && firstAvailable !== undefined) {
      changeActiveValue(firstAvailable);
    }
    wasOpen.current = detailOpen && firstAvailable !== undefined;
  }, [detailOpen, firstAvailable, changeActiveValue, resetOnOpen]);

  useTabErrorNavigation({
    errors: validationErrors,
    fieldsByTab: errorFieldsByTab,
    onTabChange: changeActiveValue,
  });

  function selectTab(tab: ReactElement<TabProps<Value>>) {
    if (tab.props.disabled) return;
    changeActiveValue(tab.props.name);
  }

  return (
    <div
      className={cn(
        "flex flex-col w-full px-0",
        pageOwnsScroll ? "flex-none" : "flex-1 min-h-0",
        className
      )}
    >
      {/* ── Fixed Tab Bar Header ── */}
      {(visibleTabs.length > 1 || alwaysShowHeader) && (
        <div
          className={cn(
            "shrink-0 pt-0 border-b border-soft flex items-center justify-between gap-2",
            isDetailLayout ? "mx-0 mb-0" : "mb-4 mx-0 px-2",
            hasDrawerSurface && "background-muted",
            headerMargin,
            effectiveHeaderClassName,
          )}
        >
          <div className="flex-1 min-w-0">
            <CarouselOverflow
              fadeSize="3.5rem"
              hideScrollbar={true}
              showArrows
              activeSelector=".selected"
              className={cn("w-full -mb-[1px]", isDetailLayout ? "px-4" : "px-0")}
            >
              <div
                className={classes}
                role="tablist"
                aria-label={ariaLabel}
                style={{ width: "max-content", minWidth: "100%", borderBottom: "none" }}
              >
                {visibleTabs.map((tab) => {
                  const selected = tab.props.name === activeValue;

                  return (
                    <button
                      key={tab.props.name}
                      type="button"
                      role="tab"
                      tabIndex={-1}
                      aria-selected={selected}
                      aria-busy={tab.props.loading ? true : undefined}
                      className={cn(
                        "whitespace-nowrap min-h-[30px] py-2.5 shrink-0",
                        tab.props.className,
                        selected && "selected",
                        selected && (tab.props.activeClassName || activeTabClassName),
                      )}
                      disabled={tab.props.disabled}
                      title={tab.props.title}
                      onClick={() => selectTab(tab)}
                    >
                      <span className="inline-flex items-center gap-1.5">
                        {renderTabIcon(tab.props.icon)}
                        {tab.props.label}
                        {renderTabCount(tab.props.count, tab.props.countTone)}
                        {tab.props.loading && (
                          <Loader2 className="size-3 animate-spin shrink-0 text-secondary-color" aria-hidden="true" />
                        )}
                      </span>
                    </button>
                  );
                })}
              </div>
            </CarouselOverflow>
          </div>
          {headerRightSlot && (
            <div className="shrink-0 flex items-center -mb-[1px]">
              {headerRightSlot}
            </div>
          )}
        </div>
      )}

      {/* ── Internal Tab Content Scroll Container ── */}
      {useScrollMask ? (
        <ScrollMask
          direction="vertical"
          fadeEdges="both"
          fadeSize="1.5rem"
          dynamic
          hideScrollbar={false}
          {...scrollMaskOptions}
          className={cn("flex-1 min-h-0 h-full", contentClassName)}
          contentClassName="flex flex-1 min-h-full flex-col"
        >
          {activeTabContent}
        </ScrollMask>
      ) : (
        <div
          className={cn(
            "flex flex-col",
            pageOwnsScroll ? "flex-none overflow-visible" : "flex-1 min-h-0 h-full",
            !pageOwnsScroll && !contentClassName?.includes("overflow") && (
              activeContentOwnsOverflow
                ? "overflow-hidden"
                : "overflow-y-auto overflow-x-hidden sataxis-custom-scrollbar [scrollbar-gutter:stable]"
            ),
            contentClassName
          )}
        >
          {activeTabContent}
        </div>
      )}
    </div>
  );
}

export default Tabs;
