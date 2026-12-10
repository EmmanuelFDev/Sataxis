import {
  useEffect,
  useLayoutEffect,
  useRef,
  useState,
  type ReactNode,
} from "react";
import { ScrollMask } from "../ScrollMask";
import { HighlightedText } from "@/components/ui/HighlightedText";
import "./ToolChips.css";
import type {
  ToolChipDetailLine,
  ToolChipIconType,
  ToolChipsProps,
} from "./ToolChips.types";

const STEP_MS = 700;

export const TOOL_CHIP_DEFAULT_ICONS: Record<string, ReactNode> = {
  think: (
    <svg width="13" height="13" viewBox="0 0 24 24" fill="currentColor">
      <path d="M12 2l2.4 7.2L22 12l-7.6 2.8L12 22l-2.4-7.2L2 12l7.6-2.8z" />
    </svg>
  ),
  write: (
    <svg
      width="13"
      height="13"
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
      strokeLinejoin="round"
    >
      <path d="M17 3a2.8 2.8 0 1 1 4 4L7.5 20.5 2 22l1.5-5.5z" />
    </svg>
  ),
  run: (
    <svg
      width="13"
      height="13"
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
      strokeLinejoin="round"
    >
      <path d="M4 17l6-5-6-5M12 19h8" />
    </svg>
  ),
  read: (
    <svg
      width="13"
      height="13"
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
      strokeLinejoin="round"
    >
      <path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z" />
      <path d="M14 2v6h6" />
    </svg>
  ),
  search: (
    <svg
      width="13"
      height="13"
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
    >
      <circle cx="11" cy="11" r="7" />
      <path d="M21 21l-4.3-4.3" />
    </svg>
  ),
  check: (
    <svg
      width="13"
      height="13"
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth="2.5"
      strokeLinecap="round"
      strokeLinejoin="round"
    >
      <path d="M20 6L9 17l-5-5" />
    </svg>
  ),
};

/* ─── EXAMPLE MOCK DATA FOR REFERENCE ONLY ───
export const EXAMPLE_TOOL_CHIP_ROWS: ToolChipRow[] = [
  {
    icon: "think",
    label: "Thinking",
    chip: "Planning the churn schedule…",
    mono: false,
    detailMono: false,
    detail: [
      { text: "Weekend demand carries pistachio, so it churns first thing Saturday morning." },
      { text: "Batch capacity leaves two evening freezer windows for overnight cold churn." },
    ],
  },
  {
    icon: "write",
    label: "Write 204 lines",
    chip: "ChurnSchedule.tsx",
    mono: true,
    detailMono: true,
    detail: [
      { text: "+ const windows = slots.filter((s) => s.temp <= -12);", tone: "add" },
      { text: '+ return schedule(windows, { hero: "pistachio" });', tone: "add" },
    ],
  },
];
───────────────────────────────────────────── */

function renderIcon(icon?: ToolChipIconType): ReactNode {
  if (!icon) return TOOL_CHIP_DEFAULT_ICONS.run;
  if (typeof icon === "string" && TOOL_CHIP_DEFAULT_ICONS[icon]) {
    return TOOL_CHIP_DEFAULT_ICONS[icon];
  }
  if (typeof icon === "object") return icon;
  return TOOL_CHIP_DEFAULT_ICONS.run;
}

function ToolChipDetailContent({
  detail,
  detailMono,
}: {
  detail: ToolChipDetailLine[];
  detailMono?: boolean;
}) {
  const [isExpanded, setIsExpanded] = useState(false);
  const [hasOverflow, setHasOverflow] = useState(false);
  const contentRef = useRef<HTMLDivElement>(null);

  const COLLAPSED_HEIGHT = 110;

  useLayoutEffect(() => {
    const el = contentRef.current;
    if (el) {
      setHasOverflow(el.scrollHeight > COLLAPSED_HEIGHT + 8);
    }
  }, [detail]);

  return (
    <div className="mt-0.5 mb-1.5 ml-2.5 flex flex-col gap-1 border-l-2 border-slate-200 py-0.5 pl-3">
      <ScrollMask
        direction="vertical"
        fadeSize="1.25rem"
        fadeEdges="both"
        dynamic={true}
        hideScrollbar={true}
        className="w-full transition-all duration-200"
        style={{
          maxHeight: hasOverflow && !isExpanded ? `${COLLAPSED_HEIGHT}px` : "none",
        }}
      >
        <div ref={contentRef} className="flex flex-col gap-1 pr-1">
          {detail.map((line, lIdx) => {
            let toneColor = "text-slate-600";
            if (line.tone === "add") toneColor = "text-emerald-600 font-medium";
            if (line.tone === "del") toneColor = "text-rose-500 font-medium";
            if (line.tone === "warn") toneColor = "text-amber-600";

            return (
              <div
                key={line.text + lIdx}
                className={`text-[11.5px] leading-relaxed break-words whitespace-normal ${detailMono ? "font-mono" : ""
                  } ${toneColor}`}
              >
                {line.text}
              </div>
            );
          })}
        </div>
      </ScrollMask>

      {/* Only show Ver más if there is genuine DOM overflow */}
      {hasOverflow && (
        <button
          type="button"
          onClick={() => setIsExpanded((prev) => !prev)}
          className="mt-0.5 flex w-fit items-center gap-1 text-[10.5px] font-semibold text-placeholder-color hover:text-slate-700 transition-colors border-none bg-transparent p-0 cursor-pointer"
        >
          <span>{isExpanded ? "Ver menos" : "Ver más"}</span>
          <svg
            width="10"
            height="10"
            viewBox="0 0 24 24"
            fill="none"
            stroke="currentColor"
            strokeWidth="2.5"
            className="transition-transform duration-150"
            style={{
              transform: isExpanded ? "rotate(180deg)" : "rotate(0deg)",
            }}
          >
            <path d="M6 9l6 6 6-6" />
          </svg>
        </button>
      )}
    </div>
  );
}

export function ToolChips({
  title,
  rows = [],
  files,
  diffs,
  showFiles,
  showDiffs,
  maxVisibleFiles,
  maxVisibleDiffs,
  moreFilesCount,
  moreDiffsCount,
  onMoreFilesClick,
  onMoreDiffsClick,
  stepMs = STEP_MS,
  autoAnimate = true,
  defaultOpen = true,
  open: controlledOpen,
  onOpenChange,
  resetKey,
  className = "",
  style,
}: ToolChipsProps) {
  // Purely data-agnostic: if no rows are passed and no title provided, render nothing
  if (!rows || rows.length === 0) {
    if (!title) return null;
  }

  const total = rows.length + 1;
  const [step, setStep] = useState(autoAnimate ? 0 : total);
  const [internalOpen, setInternalOpen] = useState(defaultOpen);
  const [openRows, setOpenRows] = useState<Set<string>>(new Set());
  const [showAllFiles, setShowAllFiles] = useState(false);

  const isOpen = controlledOpen !== undefined ? controlledOpen : internalOpen;

  useEffect(() => {
    if (autoAnimate) {
      setStep(0);
    } else {
      setStep(total);
    }
  }, [resetKey, autoAnimate, total]);

  useEffect(() => {
    if (!autoAnimate) return;
    if (step >= total) return;
    const t = setTimeout(() => setStep((s) => s + 1), stepMs);
    return () => clearTimeout(t);
  }, [step, total, stepMs, autoAnimate]);

  const toggleOpen = () => {
    const next = !isOpen;
    if (controlledOpen === undefined) {
      setInternalOpen(next);
    }
    onOpenChange?.(next);
  };

  const toggleRow = (key: string) => {
    setOpenRows((current) => {
      const next = new Set(current);
      if (next.has(key)) {
        next.delete(key);
      } else {
        next.add(key);
      }
      return next;
    });
  };

  const displayedTitle =
    title ?? `${rows.length} tool calls, 2 messages`;

  const safeFiles = files ?? diffs ?? [];
  const shouldShowFiles = showFiles !== undefined ? showFiles : (showDiffs !== undefined ? showDiffs : true);
  const maxLimit = maxVisibleFiles ?? maxVisibleDiffs ?? 3;
  const moreCount = moreFilesCount ?? moreDiffsCount;
  const onMoreClick = onMoreFilesClick ?? onMoreDiffsClick;

  const hasFiles = shouldShowFiles && safeFiles.length > 0;
  const hasOverflowFiles = safeFiles.length > maxLimit || (moreCount !== undefined && moreCount > 0);
  const remainingCount = moreCount !== undefined
    ? moreCount
    : Math.max(0, safeFiles.length - maxLimit);
  const visibleFiles = showAllFiles ? safeFiles : safeFiles.slice(0, maxLimit);

  const handleToggleMoreFiles = () => {
    setShowAllFiles((prev) => !prev);
    onMoreClick?.();
  };

  return (
    <div
      key={resetKey ? String(resetKey) : undefined}
      className={`toolchips-root min-h-[140px] w-full max-w-[420px] pb-1 ${className}`}
      style={style}
    >
      {/* Collapsed run header */}
      <button
        type="button"
        aria-expanded={isOpen}
        onClick={toggleOpen}
        className="-mx-1.5 flex w-fit items-center gap-1.5 rounded-lg px-2 py-1 text-[12.5px] text-slate-600 transition-colors duration-150 hover:bg-muted/80 focus:outline-none cursor-pointer border-none bg-transparent"
      >
        <svg
          width="12"
          height="12"
          viewBox="0 0 24 24"
          fill="none"
          stroke="currentColor"
          strokeWidth="2.2"
          strokeLinecap="round"
          strokeLinejoin="round"
          className="transition-transform duration-200 text-placeholder-color shrink-0"
          style={{ transform: isOpen ? "rotate(0deg)" : "rotate(-90deg)" }}
        >
          <path d="M6 9l6 6 6-6" />
        </svg>
        <span className="tabular-nums font-medium">{displayedTitle}</span>
      </button>

      {/* Tool call rows */}
      <div
        className="grid transition-[grid-template-rows,opacity] duration-300"
        style={{
          gridTemplateRows: isOpen ? "1fr" : "0fr",
          opacity: isOpen ? 1 : 0,
          transitionTimingFunction: "cubic-bezier(0.23, 1, 0.32, 1)",
        }}
      >
        <div className="overflow-hidden">
          <div className="mt-1 flex flex-col gap-1">
            {rows.map((row, index) => {
              const rowKey = `${row.label}-${index}`;
              const isVisible = !autoAnimate || step > index;
              const rowOpen = openRows.has(rowKey) || row.defaultOpen;

              if (!isVisible) return null;

              return (
                <div
                  key={rowKey}
                  style={{
                    animation: "toolchips-fade-up 300ms cubic-bezier(0.23, 1, 0.32, 1) both",
                  }}
                  className="flex flex-col"
                >
                  <button
                    type="button"
                    onClick={() => {
                      toggleRow(rowKey);
                      row.onClickRow?.(row);
                    }}
                    className="-mx-1 flex items-center gap-2 rounded-lg px-1.5 py-1 text-left transition-colors duration-150 hover:bg-slate-50 cursor-pointer border-none bg-transparent"
                  >
                    {/* Left Icon with Chevron if has details */}
                    <span
                      className={`flex size-4 shrink-0 items-center justify-center text-placeholder-color transition-colors ${row.detail ? "hover:text-slate-700" : ""
                        }`}
                    >
                      {row.detail && row.detail.length > 0 ? (
                        <svg
                          width="11"
                          height="11"
                          viewBox="0 0 24 24"
                          fill="none"
                          stroke="currentColor"
                          strokeWidth="2.4"
                          strokeLinecap="round"
                          strokeLinejoin="round"
                          className="transition-transform duration-200 shrink-0"
                          style={{
                            transform: rowOpen
                              ? "rotate(0deg)"
                              : "rotate(-90deg)",
                          }}
                        >
                          <path d="M6 9l6 6 6-6" />
                        </svg>
                      ) : (
                        renderIcon(row.icon)
                      )}
                    </span>

                    <span className="shrink-0 text-[12.5px] font-medium text-slate-800">
                      {row.label}
                    </span>

                    <HighlightedText
                      label={row.chip}
                      mono={row.mono}
                      onClick={
                        row.onClickChip
                          ? (e) => {
                              e.stopPropagation();
                              row.onClickChip?.(row);
                            }
                          : undefined
                      }
                    />
                  </button>

                  {/* Expanded detail with ScrollMask & Ver Más only when genuine overflow exists */}
                  {row.detail && row.detail.length > 0 && (
                    <div
                      className="grid transition-[grid-template-rows,opacity] duration-300"
                      style={{
                        gridTemplateRows: rowOpen ? "1fr" : "0fr",
                        opacity: rowOpen ? 1 : 0,
                        transitionTimingFunction: "cubic-bezier(0.23, 1, 0.32, 1)",
                      }}
                    >
                      <div className="min-h-0 overflow-hidden">
                        <ToolChipDetailContent
                          detail={row.detail}
                          detailMono={row.detailMono}
                        />
                      </div>
                    </div>
                  )}
                </div>
              );
            })}
          </div>

          {/* File chips (Optional & Expandable) */}
          {hasFiles && (!autoAnimate || step >= total) && (
            <div className="mt-2.5 flex max-w-full flex-wrap gap-1.5 border-t border-slate-200 pt-2.5">
              {visibleFiles.map((d, i) => (
                <span
                  key={d.file + i}
                  onClick={() => d.onClick?.(d)}
                  className="inline-flex h-7 max-w-full cursor-pointer items-center gap-1.5 rounded-md border border-slate-200/80 bg-white px-2 font-mono text-[11.5px] text-slate-800 shadow-2xs transition-colors duration-150 hover:bg-slate-50"
                  style={{
                    animation: `toolchips-pop-in 250ms cubic-bezier(0.23, 1, 0.32, 1) ${i * 60
                      }ms both`,
                  }}
                >
                  <span className="min-w-0 truncate">{d.file}</span>
                  {d.add !== undefined && d.add > 0 && (
                    <span className="shrink-0 text-emerald-600 tabular-nums font-semibold">
                      +{d.add}
                    </span>
                  )}
                  {d.del !== undefined && d.del > 0 && (
                    <span className="shrink-0 text-rose-500 tabular-nums font-semibold">
                      −{d.del}
                    </span>
                  )}
                </span>
              ))}

              {/* Expandable +X more / Menos button - ONLY shown when there are more items to reveal */}
              {hasOverflowFiles && (
                <button
                  type="button"
                  onClick={handleToggleMoreFiles}
                  className="inline-flex h-7 items-center rounded-md px-1.5 font-mono text-[11.5px] text-slate-500 underline decoration-transparent underline-offset-2 transition-colors duration-150 hover:text-slate-800 hover:decoration-current cursor-pointer border-none bg-transparent"
                  style={{
                    animation: `toolchips-fade-in 300ms ease-out ${visibleFiles.length * 60
                      }ms both`,
                  }}
                >
                  {showAllFiles ? "− menos" : `+${remainingCount} más`}
                </button>
              )}
            </div>
          )}
        </div>
      </div>
    </div>
  );
}

export default ToolChips;
