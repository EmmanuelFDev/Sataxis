import {
  useEffect,
  useState,
  type ReactNode,
} from "react";
import "./ThinkingState.css";
import type {
  ThinkingStateProps,
  ThinkingTraceRow,
} from "./ThinkingState.types";
import { ScrollMask } from "@/shared/ui/ScrollMask";

const TONES = ["bg-blue-500", "bg-amber-500", "bg-emerald-100", "bg-indigo-500", "bg-rose-500"];

function GlobeDot({ tone }: { tone: string }) {
  return (
    <span
      className={`flex size-3.5 shrink-0 items-center justify-center rounded-full text-white ${tone}`}
    >
      <svg
        width="9"
        height="9"
        viewBox="0 0 24 24"
        fill="none"
        stroke="currentColor"
        strokeWidth="2.5"
      >
        <circle cx="12" cy="12" r="9" />
        <path d="M3.5 12h17M12 3a14 14 0 0 1 0 18M12 3a14 14 0 0 0 0 18" />
      </svg>
    </span>
  );
}

function SpinnerDot() {
  return (
    <span className="flex size-3.5 shrink-0 items-center justify-center">
      <span className="size-2 rounded-full border-[1.5px] border-slate-300 border-t-blue-600 animate-spin" />
    </span>
  );
}

function CheckDot({ tone }: { tone?: string }) {
  return (
    <span
      className={`flex size-3.5 shrink-0 items-center justify-center rounded-full text-white ${tone || "bg-emerald-600"
        }`}
    >
      <svg
        width="8"
        height="9"
        viewBox="0 0 24 24"
        fill="none"
        stroke="currentColor"
        strokeWidth="3.5"
        strokeLinecap="round"
        strokeLinejoin="round"
      >
        <path d="M20 6L9 17l-5-5" />
      </svg>
    </span>
  );
}

function getToolColor(primary: ReactNode) {
  if (typeof primary !== "string") return "text-indigo-600 font-bold";
  const p = primary.toLowerCase();
  if (p === "read" || p === "view") return "text-purple-600 font-bold";
  if (p === "edit" || p === "write" || p === "execute") return "text-blue-600 font-bold";
  if (p === "run" || p === "sync" || p === "bash") return "text-emerald-600 font-bold";
  return "text-indigo-600 font-bold";
}

function resolveTraceRowKey(row: ThinkingTraceRow, index: number): string {
  if (row.id) return row.id;
  if (typeof row.primary === "string") return `${row.primary}-${index}`;
  return `trace-row-${index}`;
}

export function ThinkingState({
  variant = "Steps",
  activeLabel,
  doneLabel,
  query,
  rows = [],
  rowDelayMs = 650,
  initialDelayMs = 400,
  autoAnimate = true,
  expanded: controlledExpanded,
  defaultExpanded,
  collapseOnComplete = false,
  onExpandedChange,
  onComplete,
  isWorking: controlledIsWorking,
  selectedTool: controlledSelectedTool,
  onToolSelect,
  onRowClick,
  resetKey,
  className = "",
  style,
  contentMaxHeight,
}: ThinkingStateProps) {
  // If no title/label was provided, render nothing
  if (!activeLabel && !doneLabel) {
    return null;
  }

  const safeRows: ThinkingTraceRow[] = rows ?? [];
  const totalRows = safeRows.length;

  // Sequential row fulfillment state
  const [fulfilledCount, setFulfilledCount] = useState(0);
  const [internalManualExpanded, setInternalManualExpanded] = useState<boolean | null>(
    defaultExpanded !== undefined ? defaultExpanded : null
  );
  const [internalSelectedTool, setInternalSelectedTool] = useState<string | null>(null);

  useEffect(() => {
    setFulfilledCount((prev) => (prev === 0 ? prev : 0));
  }, [resetKey, totalRows]);

  useEffect(() => {
    if (!autoAnimate) {
      setFulfilledCount((prev) => (prev === totalRows ? prev : totalRows));
      return;
    }

    if (fulfilledCount >= totalRows) {
      onComplete?.();
      return;
    }

    const delay = fulfilledCount === 0 ? initialDelayMs : rowDelayMs;
    const timer = setTimeout(() => {
      setFulfilledCount((prev) => Math.min(totalRows, prev + 1));
    }, delay);

    return () => clearTimeout(timer);
  }, [fulfilledCount, totalRows, autoAnimate, rowDelayMs, initialDelayMs, onComplete, resetKey]);

  const isSimulatedWorking = fulfilledCount < totalRows;
  const isWorking =
    controlledIsWorking !== undefined ? controlledIsWorking : isSimulatedWorking;

  const currentLabel = isWorking
    ? (activeLabel ?? doneLabel)
    : (doneLabel ?? activeLabel);

  // Auto-expand opens as soon as the first row starts and stays open on completion
  const autoExpanded = collapseOnComplete
    ? isWorking
    : true;

  const expanded =
    controlledExpanded !== undefined
      ? controlledExpanded
      : internalManualExpanded !== null
        ? internalManualExpanded
        : autoExpanded;

  const selectedTool =
    controlledSelectedTool !== undefined
      ? controlledSelectedTool
      : internalSelectedTool;

  const handleToggleExpand = () => {
    const nextState = !expanded;
    if (controlledExpanded === undefined) {
      setInternalManualExpanded(nextState);
    }
    onExpandedChange?.(nextState);
  };

  const handleToolClick = (toolName: string) => {
    const nextTool = selectedTool === toolName ? null : toolName;
    if (controlledSelectedTool === undefined) {
      setInternalSelectedTool(nextTool);
    }
    onToolSelect?.(nextTool);
  };

  // Visible rows revealed up to the current progress
  const visibleRows = controlledIsWorking !== undefined
    ? safeRows
    : safeRows.slice(0, Math.max(1, fulfilledCount));

  return (
    <div
      key={`${variant}-${resetKey ?? 0}`}
      className={`thinking-state-root flex w-full max-w-[480px] flex-col ${className}`}
      style={style}
    >
      {/* Header with Sparkle and Shimmer */}
      <button
        type="button"
        aria-expanded={expanded}
        onClick={handleToggleExpand}
        className="-mx-1.5 flex w-fit items-center gap-2 rounded-lg px-2 py-1.5 transition-colors duration-150 hover:bg-muted/70 focus:outline-none cursor-pointer border-none bg-transparent"
      >
        <svg
          width="16"
          height="16"
          viewBox="0 0 24 24"
          fill={isWorking ? "#2563eb" : "#64748b"}
          className="shrink-0 transition-colors duration-200"
        >
          <path d="M12 2l2.4 7.2L22 12l-7.6 2.8L12 22l-2.4-7.2L2 12l7.6-2.8z" />
        </svg>

        {isWorking ? (
          <span className="thinking-shimmer bg-clip-text text-[13px] font-medium whitespace-nowrap text-transparent">
            {currentLabel}
          </span>
        ) : (
          <span className="thinking-fade-in text-[13px] font-medium whitespace-nowrap text-slate-700">
            {currentLabel}
          </span>
        )}

        <svg
          width="14"
          height="14"
          viewBox="0 0 24 24"
          fill="none"
          stroke="currentColor"
          strokeWidth="2.2"
          strokeLinecap="round"
          strokeLinejoin="round"
          className="text-placeholder-color transition-transform duration-300 shrink-0"
          style={{ transform: expanded ? "rotate(180deg)" : "rotate(0)" }}
        >
          <path d="M6 9l6 6 6-6" />
        </svg>
      </button>

      {/* Expandable Trace */}
      <div
        className="grid transition-[grid-template-rows,opacity] duration-300"
        style={{
          gridTemplateRows: expanded ? "1fr" : "0fr",
          opacity: expanded ? 1 : 0,
          transitionTimingFunction: "cubic-bezier(0.4, 0, 0.2, 1)",
        }}
      >
        <div className="overflow-hidden">
          <TraceContentContainer maxHeight={contentMaxHeight}>
            <div className="pt-2 pr-2">
            {/* 1. STEPS VARIANT */}
            {variant === "Steps" && (
              <div className="relative pl-6">
                <div className="flex flex-col gap-2.5">
                  {visibleRows.map((row, i) => {
                    const isFulfilled = i < fulfilledCount;
                    const isCurrent = i === fulfilledCount - 1 && isWorking;

                    return (
                      <div
                        key={resolveTraceRowKey(row, i)}
                        className="thinking-fade-up relative flex items-start gap-2 text-[12.5px] leading-relaxed"
                      >
                        {i < visibleRows.length - 1 && (
                          <span
                            aria-hidden="true"
                            className="absolute -left-[14.5px] top-3 -bottom-[22px] w-px bg-slate-200"
                          />
                        )}
                        {/* Timeline dot / checkmark */}
                        <span className="absolute -left-6 top-1 z-10 flex size-4 items-center justify-center">
                          {row.icon ? (
                            row.icon
                          ) : isCurrent ? (
                            <SpinnerDot />
                          ) : isFulfilled ? (
                            <CheckDot tone={row.tone} />
                          ) : (
                            <span className="size-1.5 rounded-full bg-slate-300" />
                          )}
                        </span>

                        <span
                          className={`min-w-0 transition-colors duration-200 ${isFulfilled
                            ? "font-medium text-slate-800"
                            : "text-slate-500"
                            }`}
                        >
                          {row.primary}
                        </span>

                        {row.secondary && (
                          <span className="shrink-0 font-mono text-xs text-placeholder-color">
                            {row.secondary}
                          </span>
                        )}
                      </div>
                    );
                  })}
                </div>
              </div>
            )}

            {/* 2. REASONING VARIANT */}
            {variant === "Reasoning" && (
              <div
                className="flex flex-col gap-2 text-[13px] leading-relaxed text-slate-600 pl-1"
              >
                {visibleRows.map((row, i) => (
                  <div
                    key={resolveTraceRowKey(row, i)}
                    className="thinking-fade-up"
                  >
                    {row.primary}
                  </div>
                ))}
              </div>
            )}

            {/* 3. SEARCH VARIANT (Query & Globe Link Pills) */}
            {variant === "Search" && (
              <div className="flex flex-col gap-2.5 pl-1">
                {query && (
                  <div className="flex items-center gap-2 text-md text-slate-500 font-mono">
                    <svg
                      width="13"
                      height="13"
                      viewBox="0 0 24 24"
                      fill="none"
                      stroke="currentColor"
                      strokeWidth="2.2"
                      className="shrink-0 text-placeholder-color"
                    >
                      <circle cx="11" cy="11" r="8" />
                      <line x1="21" y1="21" x2="16.65" y2="16.65" />
                    </svg>
                    <span>{query}</span>
                  </div>
                )}

                <div className="flex flex-wrap gap-2 pt-0.5">
                  {visibleRows.map((row, i) => (
                    <a
                      key={resolveTraceRowKey(row, i)}
                      href={row.href || "#"}
                      target="_blank"
                      rel="noreferrer"
                      className="thinking-fade-up flex items-center gap-1.5 rounded-lg border border-soft bg-white/95 px-2.5 py-1 text-[11.5px] font-medium text-slate-700 shadow-2xs transition-all duration-150 hover:bg-slate-50 hover:border-slate-300 no-underline"
                    >
                      <GlobeDot tone={row.tone || TONES[i % TONES.length]} />
                      <span>{row.primary}</span>
                      {row.secondary && (
                        <span className="text-[10.5px] text-placeholder-color font-mono">
                          ({row.secondary})
                        </span>
                      )}
                    </a>
                  ))}
                </div>
              </div>
            )}

            {/* 4. CODING VARIANT (Tools & Diffs with Colors) */}
            {variant === "Coding" && (
              <div className="flex flex-col gap-1 pl-1">
                {visibleRows.map((row, i) => {
                  const rowId = resolveTraceRowKey(row, i);
                  const toolName = typeof row.primary === "string" ? row.primary : rowId;
                  return (
                  <div
                    key={rowId}
                    onClick={() => {
                      handleToolClick(toolName);
                      onRowClick?.(row, i);
                    }}
                    className={`thinking-fade-up flex items-center justify-between gap-3 rounded-lg px-2.5 py-1 text-md font-mono transition-all duration-150 cursor-pointer ${selectedTool === toolName
                      ? "bg-muted text-slate-900 border border-soft shadow-2xs"
                      : "hover:bg-slate-50 text-slate-600"
                      }`}
                  >
                    <div className="flex items-center gap-2">
                      <span className={getToolColor(row.primary)}>
                        {row.primary}
                      </span>
                      {row.secondary && (
                        <span className="text-slate-600 font-normal">
                          {row.secondary}
                        </span>
                      )}
                    </div>

                    {(row.add !== undefined || row.del !== undefined) && (
                      <div className="flex items-center gap-1.5 text-xs font-semibold">
                        {row.add !== undefined && (
                          <span className="text-emerald-600">
                            +{row.add}
                          </span>
                        )}
                        {row.del !== undefined && (
                          <span className="text-rose-600">
                            -{row.del}
                          </span>
                        )}
                      </div>
                    )}
                  </div>
                  );
                })}
              </div>
            )}
            </div>
          </TraceContentContainer>
        </div>
      </div>
    </div>
  );
}

function TraceContentContainer({
  children,
  maxHeight,
}: {
  children: ReactNode;
  maxHeight?: string | number;
}) {
  if (maxHeight === undefined) return children;

  return (
    <ScrollMask
      direction="vertical"
      fadeEdges="both"
      fadeSize={20}
      dynamic
      hideScrollbar={false}
      maxHeight={maxHeight}
      overscroll="contain"
      className="w-full"
    >
      {children}
    </ScrollMask>
  );
}

export default ThinkingState;
