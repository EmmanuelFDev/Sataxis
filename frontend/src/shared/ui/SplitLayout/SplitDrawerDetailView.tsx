import { Drawer, DrawerClose, DrawerContent } from '@/components/ui/drawer';
import { type ReactNode } from 'react';
import { cn } from '@/lib/utils';
import { SplitDetailHeader } from './SplitDetailHeader';

export interface SplitDrawerDetailViewProps {
  open: boolean;
  title?: ReactNode;
  detailActions: ReactNode;
  showExpandButton?: boolean;
  width?: number | string;
  maxWidth?: number | string;
  contentClassName?: string;
  onExpand: () => void;
  onClose: () => void;
  detailSlot: ReactNode;
}

export function SplitDrawerDetailView({
  open,
  title = '',
  detailActions,
  showExpandButton = true,
  width = '56rem',
  maxWidth = '90vw',
  contentClassName,
  onExpand,
  onClose,
  detailSlot,
}: SplitDrawerDetailViewProps) {
  return (
    <Drawer open={open} onOpenChange={(isOpen) => { if (!isOpen) onClose(); }} swipeDirection="right">
      <DrawerContent
        style={{ width, maxWidth }}
        className="border border-soft rounded-2xl  m-2 bg-[#fffefe] shadow-2xl p-0 flex flex-col overflow-hidden outline-none"
      >
        <SplitDetailHeader
          title={title}
          detailActions={detailActions}
          layoutMode="fullscreen"
          showExpandButton={showExpandButton}
          onToggleExpand={onExpand}
          onClose={onClose}
          renderCloseButton={(closeBtn) => <DrawerClose render={closeBtn} />}
        />
        <div className={cn(
          'sataxis-custom-scrollbar flex min-h-0 flex-1 overflow-y-auto',
          contentClassName ?? 'p-4',
        )}>
          {detailSlot}
        </div>
      </DrawerContent>
    </Drawer>
  );
}
