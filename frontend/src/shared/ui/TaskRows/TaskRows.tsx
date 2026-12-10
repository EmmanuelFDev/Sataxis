import { useState, type ReactNode } from "react";
import "./TaskRows.css";
import type { TaskRowsProps, TaskRowStatus } from "./TaskRows.types";

const CheckIcon = (
  <svg
    width="13"
    height="13"
    viewBox="0 0 24 24"
    fill="none"
    stroke="currentColor"
    strokeWidth="3.5"
    strokeLinecap="round"
    strokeLinejoin="round"
    className="block"
  >
    <path d="M20 6L9 17l-5-5" />
  </svg>
);

const XIcon = (
  <svg
    width="12"
    height="12"
    viewBox="0 0 24 24"
    fill="none"
    stroke="currentColor"
    strokeWidth="3.5"
    strokeLinecap="round"
    className="block"
  >
    <path d="M18 6L6 18M6 6l12 12" />
  </svg>
);

export function TaskCircleBadge({
  status = "pending",
  stepNumber,
  tone,
  children,
}: {
  status?: TaskRowStatus;
  stepNumber?: number | string;
  tone?: "green" | "red" | "blue" | "amber" | "slate";
  children?: ReactNode;
}) {
  if (children) {
    return (
      <span className="flex size-6 shrink-0 items-center justify-center">
        {children}
      </span>
    );
  }

  if (status === "done") {
    return (
      <span className="taskrows-pop-in flex size-6 shrink-0 items-center justify-center rounded-full bg-emerald-500 text-white shadow-xs">
        {CheckIcon}
      </span>
    );
  }

  if (status === "failed") {
    return (
      <span className="taskrows-pop-in flex size-6 shrink-0 items-center justify-center rounded-full bg-rose-500 text-white shadow-xs">
        {XIcon}
      </span>
    );
  }

  const size = 24;
  const stroke = 2.2;
  const r = (size - stroke) / 2;
  const c = 2 * Math.PI * r;

  if (status === "running" || status === "loading") {
    return (
      <span
        className="relative inline-flex size-6 shrink-0 items-center justify-center select-none"
        style={{ width: size, height: size }}
      >
        <svg
          width={size}
          height={size}
          className="absolute inset-0"
          style={{ animation: "taskrows-spin 1s linear infinite" }}
        >
          <circle
            cx={size / 2}
            cy={size / 2}
            r={r}
            fill="none"
            stroke="var(--border-soft, #e2e8f0)"
            strokeWidth={stroke}
          />
          <circle
            cx={size / 2}
            cy={size / 2}
            r={r}
            fill="none"
            stroke="#2563eb"
            strokeWidth={stroke}
            strokeLinecap="round"
            strokeDasharray={`${c * 0.3} ${c * 0.7}`}
          />
        </svg>

        {stepNumber !== undefined ? (
          <svg
            width={size}
            height={size}
            className="absolute inset-0 pointer-events-none"
          >
            <text
              x="50%"
              y="50%"
              textAnchor="middle"
              dominantBaseline="central"
              className="text-xs font-bold tabular-nums"
              fill="#2563eb"
              style={{ fontFamily: "inherit" }}
            >
              {stepNumber}
            </text>
          </svg>
        ) : (
          <span className="size-2 rounded-full bg-blue-600 animate-pulse" />
        )}
      </span>
    );
  }

  // Pending status with mathematical SVG center
  const toneFillMap = {
    green: "#047857",
    red: "#be123c",
    blue: "#1d4ed8",
    amber: "#b45309",
    slate: "#334155",
  };

  const toneBgMap = {
    green: "#ecfdf5",
    red: "#fff1f2",
    blue: "#eff6ff",
    amber: "#fffbeb",
    slate: "#f8fafc",
  };

  const toneBorderMap = {
    green: "#a7f3d0",
    red: "#fecdd3",
    blue: "#bfdbfe",
    amber: "#fde68a",
    slate: "#e2e8f0",
  };

  const currentTone = tone || "slate";

  return (
    <span
      className="relative inline-flex size-6 shrink-0 items-center justify-center select-none"
      style={{ width: size, height: size }}
    >
      <svg
        width={size}
        height={size}
        className="absolute inset-0"
      >
        <circle
          cx={size / 2}
          cy={size / 2}
          r={r}
          fill={toneBgMap[currentTone]}
          stroke={toneBorderMap[currentTone]}
          strokeWidth={1.2}
        />
        <text
          x="50%"
          y="50%"
          textAnchor="middle"
          dominantBaseline="central"
          className="text-xs font-bold tabular-nums"
          fill={toneFillMap[currentTone]}
          style={{ fontFamily: "inherit" }}
        >
          {stepNumber ?? "•"}
        </text>
      </svg>
    </span>
  );
}

export function SpinnerRing({
  active,
  children,
}: {
  active?: boolean;
  children?: ReactNode;
}) {
  return (
    <TaskCircleBadge
      status={active ? "running" : "pending"}
      stepNumber={typeof children === "number" || typeof children === "string" ? children : undefined}
    >
      {typeof children !== "number" && typeof children !== "string" ? children : undefined}
    </TaskCircleBadge>
  );
}

export function StatusBadge({
  tone,
  children,
}: {
  tone: "red" | "green" | "blue" | "amber";
  children: ReactNode;
}) {
  return (
    <span
      className={`taskrows-pop-in flex size-6 shrink-0 items-center justify-center rounded-full text-white ${tone === "red"
        ? "bg-rose-500"
        : tone === "green"
          ? "bg-emerald-500"
          : tone === "blue"
            ? "bg-blue-500"
            : "bg-amber-500"
        }`}
    >
      {children}
    </span>
  );
}

export function TaskRows({
  variant = "Capsules",
  rows = [],
  openRows: controlledOpenRows,
  defaultOpenRows = {},
  onToggleRow,
  resetKey,
  className = "",
  style,
}: TaskRowsProps) {
  const [internalOpen, setInternalOpen] = useState<Record<string, boolean>>(
    defaultOpenRows
  );

  const openState = controlledOpenRows !== undefined ? controlledOpenRows : internalOpen;

  // Purely data-agnostic: if no rows are passed, return null
  if (!rows || rows.length === 0) {
    return null;
  }

  const handleToggle = (key: string, currentOpen: boolean) => {
    const next = !currentOpen;
    if (controlledOpenRows === undefined) {
      setInternalOpen((prev) => ({ ...prev, [key]: next }));
    }
    onToggleRow?.(key, next);
  };

  const isList = variant === "List";

  return (
    <div
      key={resetKey ? String(resetKey) : undefined}
      className={`flex w-full max-w-[480px] flex-col ${isList
        ? "gap-0 self-start overflow-hidden rounded-xl border border-slate-200/80 bg-white shadow-xs"
        : "min-h-[140px] gap-2.5"
        } ${className}`}
      style={style}
    >
      {rows.map((row, i) => {
        const isOpen = openState[row.key] ?? false;
        const rowStatus = row.status ?? "pending";

        return (
          <div
            key={row.key}
            className={`self-stretch overflow-hidden transition-[border-radius,box-shadow] duration-300 ${isList
              ? "border-b border-soft last:border-0"
              : "border border-slate-200/70 bg-white shadow-xs"
              }`}
            style={{
              borderRadius: isList ? 0 : isOpen ? 14 : 22,
              animation: `taskrows-fade-up 450ms cubic-bezier(0.23, 1, 0.32, 1) ${i * 80
                }ms both`,
            }}
          >
            <button
              type="button"
              aria-expanded={isOpen}
              onClick={() => handleToggle(row.key, isOpen)}
              className="flex h-11 w-full items-center gap-2.5 px-3 text-left transition-colors duration-150 hover:bg-slate-50/80 focus:outline-none cursor-pointer"
            >
              {/* Perfectly Centered 24x24 Circle Badge */}
              <span className="flex size-6 shrink-0 items-center justify-center">
                {row.badge ?? (
                  <TaskCircleBadge
                    status={rowStatus}
                    stepNumber={i + 1}
                  />
                )}
              </span>

              <span className="min-w-0 flex-1 truncate text-[13px] font-medium text-slate-800">
                {row.label}
              </span>

              {row.amount && (
                <span className="text-[12.5px] text-slate-500 tabular-nums shrink-0">
                  {row.amount}
                </span>
              )}

              {row.pill}

              <span
                aria-hidden="true"
                className="flex size-7 shrink-0 items-center justify-center rounded-full text-placeholder-color"
              >
                <svg
                  width="15"
                  height="15"
                  viewBox="0 0 24 24"
                  fill="none"
                  stroke="currentColor"
                  strokeWidth="2.2"
                  strokeLinecap="round"
                  strokeLinejoin="round"
                  className="transition-transform duration-300"
                  style={{ transform: isOpen ? "rotate(180deg)" : "rotate(0)" }}
                >
                  <path d="M6 9l6 6 6-6" />
                </svg>
              </span>
            </button>

            {/* Dropdown detail */}
            <div
              className="grid transition-[grid-template-rows,opacity] duration-300"
              style={{
                gridTemplateRows: isOpen ? "1fr" : "0fr",
                opacity: isOpen ? 1 : 0,
                transitionTimingFunction: "cubic-bezier(0.23, 1, 0.32, 1)",
              }}
            >
              <div className="overflow-hidden">
                <div className="mb-2.5 grid grid-cols-[24px_1fr] gap-2.5 px-3">
                  <span aria-hidden="true" className="mx-auto h-full w-px bg-slate-200" />
                  <div className="flex flex-col gap-1.5 py-0.5">
                    {row.details?.map((d, j) => (
                      <div
                        key={d.label + j}
                        className="flex items-center justify-between"
                        style={
                          isOpen
                            ? {
                              animation: `taskrows-fade-up 300ms cubic-bezier(0.23, 1, 0.32, 1) ${120 + j * 100
                                }ms both`,
                            }
                            : undefined
                        }
                      >
                        <span className="text-md text-slate-600">{d.label}</span>
                        <span className="font-mono text-[11.5px] text-placeholder-color tabular-nums">
                          {d.meta}
                        </span>
                      </div>
                    ))}
                  </div>
                </div>
              </div>
            </div>
          </div>
        );
      })}
    </div>
  );
}

export default TaskRows;
