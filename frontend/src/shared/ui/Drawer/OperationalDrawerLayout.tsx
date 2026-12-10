import React, { cloneElement, useCallback, useEffect, useRef, useState, type ReactElement, type ReactNode } from 'react';
import { animate } from 'framer-motion';
import { Drawer, DrawerContent } from '@/components/ui/drawer';
import { cn } from '@/lib/utils';
import { DetailHeader } from '@/shared/ui/DetailHeader';
import { SplitDetailHeader } from '@/shared/ui/SplitLayout/SplitDetailHeader';
import { DrawerTabs } from '@/shared/ui/Tabs/DrawerTabs';
import { Tab, type TabProps } from '@/shared/ui/Tabs/Tabs';

export interface OperationalDrawerTab<Name extends string = string> {
  name: Name;
  label: ReactNode;
  icon?: TabProps<Name>['icon'];
  count?: number;
  countTone?: TabProps<Name>['countTone'];
  children: ReactNode;
  contentLayout?: TabProps<Name>['contentLayout'];
}

export interface OperationalDrawerLayoutProps<Name extends string = string> {
  open: boolean;
  onClose: () => void;
  onCloseComplete?: () => void;
  title: ReactNode;
  heading?: ReactNode;
  subtitle?: ReactNode;
  headerActions?: ReactNode;
  headerBadges?: ReactNode;
  tabs?: readonly OperationalDrawerTab<Name>[];
  defaultTab?: Name;
  children?: ReactNode;
  contentTabLabel?: ReactNode;
  footer?: ReactNode;
  isSubmitting?: boolean;
  disabled?: boolean;
  modal?: boolean;
  width?: 'compact' | 'standard' | 'expanded' | 'wide';
  className?: string;
  bodyClassName?: string;
  footerClassName?: string;
  onKeyDown?: React.KeyboardEventHandler<HTMLDivElement>;
}

const DRAWER_WIDTHS: Record<NonNullable<OperationalDrawerLayoutProps['width']>, string> = {
  compact: '42rem',
  standard: '56rem',
  expanded: '64rem',
  wide: '72rem',
};

/**
 * Superficie canónica para revisar y ejecutar operaciones gobernadas.
 * Centraliza el chrome del drawer, la identidad, las pestañas, el scroll y el pie fijo.
 */
export function OperationalDrawerLayout<Name extends string = string>({
  open,
  onClose,
  onCloseComplete,
  title,
  heading = title,
  subtitle,
  headerActions,
  headerBadges,
  tabs,
  defaultTab,
  children,
  contentTabLabel = 'Detalle',
  footer,
  isSubmitting = false,
  disabled = false,
  modal = true,
  width = 'standard',
  className,
  bodyClassName,
  footerClassName,
  onKeyDown,
}: OperationalDrawerLayoutProps<Name>) {
  const [maximized, setMaximized] = useState(false);
  const animatedWidthValue = useRef(Number.parseFloat(DRAWER_WIDTHS[width]));
  const [animatedWidth, setAnimatedWidth] = useState(DRAWER_WIDTHS[width]);
  const busy = disabled || isSubmitting;
  const close = useCallback(() => {
    if (!busy) onClose();
  }, [busy, onClose]);

  useEffect(() => {
    if (!open) setMaximized(false);
  }, [open]);

  useEffect(() => {
    const target = Number.parseFloat(DRAWER_WIDTHS[width]);
    const controls = animate(animatedWidthValue.current, target, {
      duration: 0.28,
      ease: [0.16, 1, 0.3, 1],
      onUpdate: value => {
        animatedWidthValue.current = value;
        setAnimatedWidth(`${value}rem`);
      },
    });
    return () => controls.stop();
  }, [width]);

  useEffect(() => {
    if (!open) return;
    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key !== 'Escape' || event.defaultPrevented) return;
      event.preventDefault();
      close();
    };
    window.addEventListener('keydown', handleKeyDown);
    return () => window.removeEventListener('keydown', handleKeyDown);
  }, [close, open]);

  const resolvedTabs: readonly OperationalDrawerTab<Name>[] = tabs?.length
    ? tabs
    : [{ name: 'detail' as Name, label: contentTabLabel, children }];
  const initialTab = defaultTab ?? resolvedTabs[0]?.name;
  return (
    <Drawer
      open={open}
      modal={modal}
      swipeDirection="right"
      onOpenChangeComplete={nextOpen => { if (!nextOpen) onCloseComplete?.(); }}
      onOpenChange={(nextOpen, details) => {
        if (nextOpen) return;
        if (busy) {
          details.cancel();
          return;
        }
        onClose();
      }}
    >
      <DrawerContent
        aria-label={typeof title === 'string' ? title : undefined}
        style={{
          width: maximized ? 'calc(100vw - 1rem)' : animatedWidth,
          maxWidth: maximized ? 'calc(100vw - 1rem)' : '94vw',
        }}
        className={cn(
          'm-2 flex flex-col overflow-hidden rounded-2xl border border-soft bg-[#fffefe] p-0 shadow-2xl outline-none',
          className,
        )}
      >
        <SplitDetailHeader
          title={title}
          detailActions={headerActions}
          isDrawer
          isMaximized={maximized}
          layoutMode={maximized ? 'split' : 'drawer'}
          onToggleExpand={() => setMaximized(current => !current)}
          onClose={close}
          renderCloseButton={defaultButton => cloneElement(
            defaultButton as ReactElement<React.ButtonHTMLAttributes<HTMLButtonElement>>,
            { disabled: busy, 'aria-disabled': busy },
          )}
        />

        <div className="flex min-h-0 flex-1 flex-col bg-background" onKeyDown={onKeyDown}>
          <DetailHeader>
            <DetailHeader.Top>
              <DetailHeader.Identity>
                <DetailHeader.Avatar gradient="from-sky-500 via-blue-600 to-indigo-600" />
                <DetailHeader.Headings>
                  <DetailHeader.Title>{heading}</DetailHeader.Title>
                  {subtitle && <DetailHeader.Subtitle>{subtitle}</DetailHeader.Subtitle>}
                </DetailHeader.Headings>
              </DetailHeader.Identity>
              {headerBadges && <DetailHeader.Badges>{headerBadges}</DetailHeader.Badges>}
            </DetailHeader.Top>
          </DetailHeader>

          <DrawerTabs<Name>
            defaultValue={initialTab}
            alwaysShowHeader
            ariaLabel="Secciones de la operación"
            contentClassName={cn('min-h-0', bodyClassName)}
          >
            {resolvedTabs.map(tab => (
              <Tab<Name>
                key={tab.name}
                name={tab.name}
                label={tab.label}
                icon={tab.icon}
                count={tab.count}
                countTone={tab.countTone}
                contentLayout={tab.contentLayout}
              >
                {tab.children}
              </Tab>
            ))}
          </DrawerTabs>
        </div>

        {footer && (
          <div className={cn(
            'flex shrink-0 items-center justify-end gap-2 border-t border-soft bg-background p-3',
            footerClassName,
          )}>
            {footer}
          </div>
        )}
      </DrawerContent>
    </Drawer>
  );
}

export default OperationalDrawerLayout;
