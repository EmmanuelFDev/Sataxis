import { type ReactNode } from 'react';
import { ChevronRight } from 'lucide-react';
import { cn } from '@/lib/utils';
import { DATA_TABLE_GROUP_BACKGROUNDS } from './dataTableGroupBackgrounds';

export interface DataTableGroupHeaderProps {
    title: ReactNode;
    count?: number;
    icon?: ReactNode;
    backgroundClassName?: string;
    className?: string;
    isCollapsed?: boolean;
    collapsible?: boolean;
    onToggle?: () => void;
    depth?: number;
    testId?: string;
}

export function DataTableGroupHeader({
    title,
    count,
    icon,
    backgroundClassName,
    className,
    isCollapsed = false,
    collapsible = false,
    onToggle,
    depth = 0,
    testId,
}: DataTableGroupHeaderProps) {
    const indentStyle = depth > 0 ? { marginLeft: `${depth * 24}px` } : undefined;

    return (
        <div
            data-testid={testId}
            className={cn(
                'group mx-0 w-full my-0.5 min-h-9 w-auto shrink-0 overflow-hidden rounded-lg transition-colors cursor-default px-3 flex items-center',
                backgroundClassName ?? DATA_TABLE_GROUP_BACKGROUNDS.default,
                className,
            )}
            style={indentStyle}
        >
            <button
                type="button"
                aria-expanded={collapsible ? !isCollapsed : undefined}
                aria-disabled={!collapsible}
                onClick={() => collapsible && onToggle?.()}
                className={cn(
                    'inline-flex items-center gap-2 w-fit h-fit !rounded-none !bg-transparent !p-0 text-left text-primary-color select-none',
                    collapsible ? 'cursor-pointer' : 'cursor-default',
                )}
            >
                {collapsible && (
                    <ChevronRight
                        aria-hidden="true"
                        className={cn(
                            'size-3.5 shrink-0 text-black transition-[transform,opacity] duration-150 dark:text-white',
                            isCollapsed && 'opacity-100',
                            !isCollapsed && 'rotate-90 opacity-35 group-hover:opacity-100',
                        )}
                    />
                )}
                {icon && (
                    <span className="inline-flex size-3.5 shrink-0 items-center justify-center" aria-hidden="true">
                        {icon}
                    </span>
                )}
                <span className="inline-flex h-3.5 items-center min-w-0">
                    <span className="truncate text-xs font-semibold">
                        {title}
                    </span>
                </span>
                {count !== undefined && (
                    <span className="inline-flex h-3.5 items-center shrink-0 text-[11px] font-normal tabular-nums text-secondary-color">
                        ({count})
                    </span>
                )}
            </button>
        </div>
    );
}
