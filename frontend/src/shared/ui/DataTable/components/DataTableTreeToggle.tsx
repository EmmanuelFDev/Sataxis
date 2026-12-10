import { ChevronRight } from 'lucide-react';
import React from 'react';
import { cn } from '@/lib/utils';

export interface DataTableTreeToggleProps {
  isExpanded: boolean;
  onClick?: (e: React.MouseEvent) => void;
  title?: string;
  visible?: boolean;
}

export const DataTableTreeToggle = React.memo(function DataTableTreeToggle({
  isExpanded,
  onClick,
  title,
  visible = true,
}: DataTableTreeToggleProps) {
  return (
    <div
      onClick={visible && onClick ? onClick : undefined}
      className={cn(
        'h-full w-12 ml-[-10px] flex items-center justify-center select-none shrink-0',
        visible && onClick
          ? 'cursor-pointer text-slate-700 dark:text-slate-200 hover:text-slate-950 transition-colors group/expand'
          : 'pointer-events-none'
      )}
      title={visible ? title : undefined}
      aria-hidden={!visible}
    >
      {visible && (
        <ChevronRight
          className={cn(
            'h-4 w-4 stroke-[2.5] text-slate-700 dark:text-slate-200 group-hover/expand:text-slate-950 transition-transform duration-200 pointer-events-none shrink-0',
            isExpanded && 'rotate-90 text-primary-color group-hover/expand:text-primary-color'
          )}
        />
      )}
    </div>
  );
});
