import { createContext, useContext, type FormEvent, type ReactNode } from 'react';
import { DetailPanelFooter, type DetailPanelFooterProps } from './DetailPanelFooter';
import { SplitLayoutContext } from './SplitLayoutContext';
import { cn } from '@/lib/utils';

interface DetailPanelContextType {
  isExpanded: boolean;
  pageOwnsScroll: boolean;
}

const DetailPanelContext = createContext<DetailPanelContextType>({
  isExpanded: true,
  pageOwnsScroll: false,
});

export interface DetailPanelProps {
  onSubmit?: (e: FormEvent) => Promise<void> | void;
  fillAvailableHeight?: boolean;
  className?: string;
  children: ReactNode;
}

/**
 * Compound DetailPanel layout component.
 * Allows clean composition:
 * <DetailPanel onSubmit={...}>
 *   <DetailPanel.Header tags={...}>
 *     <DetailPanel.Title>...</DetailPanel.Title>
 *     <DetailPanel.Subtitle>...</DetailPanel.Subtitle>
 *     <DetailPanel.Actions>...</DetailPanel.Actions>
 *   </DetailPanel.Header>
 *   <DetailPanel.Body aside={<DetailPanel.Aside>...</DetailPanel.Aside>}>
 *     {children}
 *   </DetailPanel.Body>
 *   <DetailPanel.Footer onCancel={...} saveLabel="Guardar" />
 * </DetailPanel>
 */
export function DetailPanel({ onSubmit, fillAvailableHeight = false, className, children }: DetailPanelProps) {
  const splitCtx = useContext(SplitLayoutContext);
  const isExpanded = splitCtx ? splitCtx.isMaximized || splitCtx.isNavigatedView : true;
  const pageOwnsScroll = Boolean(splitCtx?.isNavigatedView) && !fillAvailableHeight;

  return (
    <DetailPanelContext.Provider value={{ isExpanded, pageOwnsScroll }}>
      <form
        onSubmit={onSubmit}
        className={cn(
          "flex flex-col w-full",
          pageOwnsScroll
            ? "min-h-full h-auto flex-none justify-start"
            : "h-full flex-1 min-h-0 justify-between",
          className
        )}
      >
        {children}
      </form>
    </DetailPanelContext.Provider>
  );
}

// ── Header Subcomponents ──

export interface DetailPanelHeaderProps {
  tags?: ReactNode;
  className?: string;
  children?: ReactNode;
}

export function DetailPanelHeader({ tags, className, children }: DetailPanelHeaderProps) {
  return (
    <div className={cn("shrink-0 px-4 pt-3 pb-0 w-full", className)}>
      {tags && <div className="flex items-center gap-2 mb-1">{tags}</div>}
      <div className="flex items-start justify-between ">
        <div className="flex-1 min-w-0 flex gap-1.5 flex-col">{children}</div>
      </div>
    </div>
  );
}

export function DetailPanelTitle({ children, className }: { children: ReactNode; className?: string }) {
  if (typeof children !== 'string') return <>{children}</>;
  return <h2 className={cn("text-base m-0 font-bold text-[var(--text-primary-color)]", className)}>{children}</h2>;
}

export function DetailPanelSubtitle({ children, className }: { children: ReactNode; className?: string }) {
  if (typeof children !== 'string') return <>{children}</>;
  return <p className={cn("text-xs text-[var(--text-placeholder-color)] mt-0", className)}>{children}</p>;
}

export function DetailPanelHeaderActions({ children, className }: { children: ReactNode; className?: string }) {
  return <div className={cn("shrink-0 flex items-center gap-2", className)}>{children}</div>;
}

// ── Body Subcomponents ──

export interface DetailPanelBodyProps {
  /** If true, the body scrolls itself. If false, inner components (like Tabs) handle their own scroll */
  scrollable?: boolean;
  /** Lets inner flex layouts consume the remaining panel height, even in navigated views. */
  fillAvailableHeight?: boolean;
  aside?: ReactNode;
  className?: string;
  children: ReactNode;
  noTopPadding?: boolean;
}

export function DetailPanelBody({
  scrollable = false,
  fillAvailableHeight = false,
  aside,
  className,
  children,
  noTopPadding: explicitNoTopPadding,
}: DetailPanelBodyProps) {
  const { isExpanded, pageOwnsScroll } = useContext(DetailPanelContext);
  const splitCtx = useContext(SplitLayoutContext);
  const showAside = Boolean(aside && isExpanded);
  const isTabbedDetail = Boolean(splitCtx?.hasTabs);
  const noTopPadding = explicitNoTopPadding ?? isTabbedDetail;
  const bodyOwnsAvailableHeight = fillAvailableHeight || !pageOwnsScroll;

  return (
    <div
      className={cn(
        "w-full overflow-x-hidden",
        isTabbedDetail ? "p-0" : "p-3",
        noTopPadding && !isTabbedDetail && "pt-0",
        bodyOwnsAvailableHeight
          ? "flex-1 min-h-0"
          : "block flex-none overflow-y-visible",
        bodyOwnsAvailableHeight && (
          scrollable
            ? "overflow-y-auto sataxis-custom-scrollbar"
            : "flex flex-col"
        ),
        className
      )}
    >
      {showAside ? (
        <div className="grid grid-cols-1 lg:grid-cols-[1fr_260px] xl:grid-cols-[1fr_280px] gap-8 items-start w-full">
          <div className="flex-1 min-w-0 flex flex-col">{children}</div>
          <aside className="w-full flex flex-col gap-5 pt-1 lg:border-l border-soft lg:pl-6">
            {aside}
          </aside>
        </div>
      ) : (
        children
      )}
    </div>
  );
}

export function DetailPanelAside({ children, className }: { children: ReactNode; className?: string }) {
  const { isExpanded } = useContext(DetailPanelContext);
  if (!isExpanded) return null;

  return (
    <aside className={cn("w-full flex flex-col gap-5 pt-1 lg:border-l border-soft lg:pl-6", className)}>
      {children}
    </aside>
  );
}

import { DetailPanelLoading, type DetailPanelLoadingProps } from './DetailPanelLoading';
import { DetailPanelError, type DetailPanelErrorProps } from './DetailPanelError';

export { DetailPanelLoading, DetailPanelError };
export type { DetailPanelLoadingProps, DetailPanelErrorProps };

// ── Footer Subcomponent ──
export function DetailPanelFooterCompound(props: DetailPanelFooterProps) {
  return <DetailPanelFooter {...props} />;
}

// Attach Compound Components
DetailPanel.Header = DetailPanelHeader;
DetailPanel.Title = DetailPanelTitle;
DetailPanel.Subtitle = DetailPanelSubtitle;
DetailPanel.Actions = DetailPanelHeaderActions;
DetailPanel.Body = DetailPanelBody;
DetailPanel.Aside = DetailPanelAside;
DetailPanel.Footer = DetailPanelFooterCompound;
DetailPanel.Loading = DetailPanelLoading;
DetailPanel.Error = DetailPanelError;

export default DetailPanel;
