import { DrawerTitle } from '@/components/ui/drawer';
import { cn } from '@/lib/utils';
import React, { type ReactNode } from 'react';
import { DetailHeaderToolbar } from './DetailHeaderToolbar';
import type { SplitLayoutMode } from './SplitLayoutContext';

export interface SplitDetailHeaderProps {
  title?: ReactNode;
  detailActions?: ReactNode;
  navigationSlot?: ReactNode;
  isMaximized?: boolean;
  layoutMode?: SplitLayoutMode;
  showExpandButton?: boolean;
  isDrawer?: boolean;
  onToggleExpand: () => void;
  onClose: () => void;
  renderCloseButton?: (defaultButton: React.ReactElement) => ReactNode;
  className?: string;
  borderBottom?: boolean;
  noBottomPadding?: boolean;
  height?: number | string;
  style?: React.CSSProperties;
}

export function SplitDetailHeader({
  title = '',
  detailActions,
  navigationSlot,
  isMaximized = false,
  layoutMode = 'split',
  showExpandButton = true,
  isDrawer = false,
  onToggleExpand,
  onClose,
  renderCloseButton,
  className,
  borderBottom = true,
  noBottomPadding = false,
  height,
  style,
}: SplitDetailHeaderProps) {
  const titleClass = "text-sm font-bold text-slate-900 tracking-normal select-none truncate max-w-[75%]";
  const stringTitle = typeof title === 'string' ? title : undefined;

  const resolvedHeightStyle = height !== undefined
    ? {
        height: typeof height === 'number' ? `${height}px` : height,
        minHeight: typeof height === 'number' ? `${height}px` : height,
      }
    : undefined;

  return (
    <div
      style={{
        ...resolvedHeightStyle,
        ...style,
      }}
      className={cn(
        'flex items-center justify-between px-4 shrink-0',
        height === undefined && (noBottomPadding ? 'pt-2 pb-0 min-h-[36px]' : 'py-2 min-h-[40px]'),
        height !== undefined && (noBottomPadding ? 'pt-2 pb-0' : ''),
        borderBottom && 'border-b border-soft',
        className
      )}
    >
      {isDrawer ? (
        <DrawerTitle className={titleClass} title={stringTitle}>
          {title}
        </DrawerTitle>
      ) : (
        <span className={titleClass} title={stringTitle}>
          {title}
        </span>
      )}
      <DetailHeaderToolbar
        detailActions={detailActions}
        navigationSlot={navigationSlot}
        isMaximized={isMaximized}
        layoutMode={layoutMode}
        showExpandButton={showExpandButton}
        onToggleExpand={onToggleExpand}
        onClose={onClose}
        renderCloseButton={renderCloseButton}
      />
    </div>
  );
}
