import React, { ReactNode } from "react";
import { cn } from "@/lib/utils";

interface UiTooltipContentProps {
    title: ReactNode;
    subtitle?: ReactNode;
    description?: ReactNode;
    icon?: ReactNode;
    badge?: ReactNode;
    className?: string;
    minWidth?: string;
    maxWidth?: string;
    maxHeight?: string;
    minHeight?: string;
}

export const UiTooltipContent: React.FC<UiTooltipContentProps> = ({
    title,
    subtitle,
    description,
    icon,
    badge,
    className,
    minWidth = "180px",
    maxWidth = "350px",
    maxHeight,
    minHeight,
}) => {
    return (
        <div className={cn("flex flex-col gap-0 p-2", className)} style={{ minWidth, maxWidth }}>
            <div className="flex items-start gap-3">
                {icon && (
                    <div className="shrink-0 text-primary w-3 h-3 mt-0.5 flex items-center justify-center child:h-full child:w-full">
                        {icon}
                    </div>
                )}
                <div className="flex flex-col flex-1 min-w-0">
                    <div className="flex justify-between items-center w-full gap-2">
                        <span className="font-bold text-sm leading-tight">
                            {title}
                        </span>
                        {badge && (
                            <div className="shrink-0">
                                {badge}
                            </div>
                        )}
                    </div>
                    {subtitle && (
                        <div className="mt-1">
                            {typeof subtitle === "string" ? (
                                <p className="text-sm leading-tight opacity-90">
                                    {subtitle}
                                </p>
                            ) : (
                                <div className="text-sm leading-tight opacity-90">
                                    {subtitle}
                                </div>
                            )}
                        </div>
                    )}
                </div>
            </div>

            {description && (
                <div className="border-t border-soft pt-2 mt-1">
                    {typeof description === "string" ? (
                        <p
                            className="text-sm leading-relaxed pr-2 overflow-y-auto thin-scrollbar text-muted-foreground"
                            style={{
                                minHeight,
                                maxHeight: maxHeight || '120px'
                            }}
                        >
                            {description}
                        </p>
                    ) : (
                        <div
                            className="overflow-y-auto thin-scrollbar text-sm"
                            style={{ minHeight, maxHeight: maxHeight || '120px' }}
                        >
                            {description}
                        </div>
                    )}
                </div>
            )}
        </div>
    );
};
