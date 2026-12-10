import { useEffect, useState, type ReactNode } from "react";
import { ChevronLeft, ChevronRight } from "lucide-react";
import { cn } from "@/lib/utils";

export interface UiTooltipPage {
  icon?: ReactNode;
  eyebrow?: ReactNode;
  title?: ReactNode;
  subtitle?: ReactNode;
  meta?: ReactNode;
}

export interface UiTooltipPopoverCardProps {
  pages: readonly UiTooltipPage[];
  initialPage?: number;
  pageIndex?: number;
  onPageIndexChange?: (nextIndex: number) => void;
  className?: string;
}

export function UiTooltipPopoverCard({
  pages,
  initialPage = 0,
  pageIndex: controlledPageIndex,
  onPageIndexChange,
  className,
}: UiTooltipPopoverCardProps) {
  const maxIndex = Math.max(0, pages.length - 1);
  const clampedInitial = Math.min(Math.max(0, initialPage), maxIndex);
  const [internalPageIndex, setInternalPageIndex] = useState(clampedInitial);

  const rawPageIndex = controlledPageIndex ?? internalPageIndex;
  const setPage = (nextIndex: number) => {
    const clamped = Math.min(Math.max(0, nextIndex), maxIndex);
    if (controlledPageIndex === undefined) {
      setInternalPageIndex(clamped);
    }
    onPageIndexChange?.(clamped);
  };

  useEffect(() => {
    if (controlledPageIndex === undefined) {
      setInternalPageIndex((current) => Math.min(current, maxIndex));
    }
  }, [controlledPageIndex, maxIndex]);

  if (pages.length === 0) return null;

  const safeIndex = Math.min(Math.max(0, rawPageIndex), maxIndex);
  const current = pages[safeIndex];
  const hasPagination = pages.length > 1;
  const isFirst = safeIndex === 0;
  const isLast = safeIndex >= maxIndex;

  return (
    <div
      className={cn(
        "flex w-[340px] max-w-[90vw] flex-col gap-2.5 bg-white p-4 text-left text-zinc-900",
        className,
      )}
    >
      <div className={cn("flex flex-col gap-2.5", hasPagination && "min-h-[124px]")}>
        {(current.icon || current.eyebrow) && (
          <div className="flex items-center gap-2 text-xs font-medium text-zinc-500">
            {current.icon && (
              <span className="inline-flex size-5 shrink-0 items-center justify-center rounded-md">
                {current.icon}
              </span>
            )}
            {current.eyebrow && <span className="truncate">{current.eyebrow}</span>}
          </div>
        )}

        {current.title && (
          <h4 className="m-0 text-[15px] font-semibold leading-snug text-zinc-900">
            {current.title}
          </h4>
        )}

        {current.subtitle && (
          <div className="text-[13px] leading-relaxed text-zinc-600">
            {current.subtitle}
          </div>
        )}

        {current.meta && (
          <div className="mt-auto truncate rounded-lg bg-zinc-100/90 px-2.5 py-1.5 font-mono text-[12px] text-zinc-500">
            {current.meta}
          </div>
        )}
      </div>

      {hasPagination && (
        <div className="flex items-center gap-2 pt-0.5 text-xs text-zinc-500 select-none">
          <button
            type="button"
            aria-label="Página anterior"
            aria-disabled={isFirst}
            onMouseDown={(event) => event.preventDefault()}
            onPointerDown={(event) => event.stopPropagation()}
            onClick={(event) => {
              event.stopPropagation();
              if (isFirst) return;
              setPage(safeIndex - 1);
            }}
            className={cn(
              "inline-flex size-6 shrink-0 items-center justify-center !rounded-md !border-0 !bg-transparent !p-0 !m-0 !min-w-0 !shadow-none !text-zinc-500 transition-colors",
              isFirst
                ? "opacity-35 cursor-default"
                : "cursor-pointer hover:!bg-zinc-100 hover:!text-zinc-900",
            )}
          >
            <ChevronLeft className="size-3.5 shrink-0" aria-hidden="true" />
          </button>
          <span className="tabular-nums text-[12px]">
            <strong className="font-semibold text-zinc-900">{safeIndex + 1}</strong>
            <span className="text-zinc-400">/{pages.length}</span>
          </span>
          <button
            type="button"
            aria-label="Página siguiente"
            aria-disabled={isLast}
            onMouseDown={(event) => event.preventDefault()}
            onPointerDown={(event) => event.stopPropagation()}
            onClick={(event) => {
              event.stopPropagation();
              if (isLast) return;
              setPage(safeIndex + 1);
            }}
            className={cn(
              "inline-flex size-6 shrink-0 items-center justify-center !rounded-md !border-0 !bg-transparent !p-0 !m-0 !min-w-0 !shadow-none !text-zinc-500 transition-colors",
              isLast
                ? "opacity-35 cursor-default"
                : "cursor-pointer hover:!bg-zinc-100 hover:!text-zinc-900",
            )}
          >
            <ChevronRight className="size-3.5 shrink-0" aria-hidden="true" />
          </button>
        </div>
      )}
    </div>
  );
}

export interface UiTooltipTriggerBadgeProps {
  icon?: ReactNode;
  label: ReactNode;
  countSuffix?: ReactNode;
  className?: string;
}

/** Trigger gris tipo pill/cita para acompañar la variante popover de UiTooltip. */
export function UiTooltipTriggerBadge({
  icon,
  label,
  countSuffix,
  className,
}: UiTooltipTriggerBadgeProps) {
  return (
    <span
      className={cn(
        "inline-flex items-center gap-1.5 rounded-full bg-zinc-100 px-2.5 py-0.5 text-xs font-medium text-zinc-800 transition-colors hover:bg-zinc-200/80 select-none",
        className,
      )}
    >
      {icon && (
        <span className="inline-flex size-4 shrink-0 items-center justify-center">
          {icon}
        </span>
      )}
      <span>{label}</span>
      {countSuffix && (
        <span className="text-zinc-500 font-normal">{countSuffix}</span>
      )}
    </span>
  );
}
