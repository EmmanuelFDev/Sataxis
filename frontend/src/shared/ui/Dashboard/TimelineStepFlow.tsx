import { cn } from "@/lib/utils";
import { Check } from "lucide-react";
import { type ReactNode } from "react";

export interface TimelineStepItem {
  id?: string | number;
  title: string;
  highlightText?: string;
  description?: string;
  icon?: ReactNode;
  status?: "completed" | "active" | "pending";
}

export interface TimelineStepFlowProps {
  title?: string;
  steps: TimelineStepItem[];
  className?: string;
}

/**
 * TimelineStepFlow: Stepper vertical conectado con línea continua (estilo Vercel PPR).
 * Ideal para representar fases de certificación, pipelines de sincronización o etapas de remediación.
 */
export function TimelineStepFlow({
  title,
  steps,
  className,
}: TimelineStepFlowProps) {
  return (
    <div className={cn("flex flex-col select-none", className)}>
      {title && (
        <h4 className="text-xs font-semibold uppercase tracking-wider text-zinc-500 dark:text-zinc-400 mb-4">
          {title}
        </h4>
      )}

      <div className="relative flex flex-col pl-3">
        {steps.map((step, idx) => {
          const isLast = idx === steps.length - 1;
          const isCompleted = step.status === "completed";
          const isActive = step.status === "active";

          return (
            <div key={step.id ?? idx} className="relative flex items-start gap-4 pb-6 last:pb-0">
              {/* Connecting Vertical Line */}
              {!isLast && (
                <div
                  className={cn(
                    "absolute left-[13px] top-[26px] bottom-0 w-[1.5px]",
                    isCompleted ? "bg-zinc-900 dark:bg-zinc-100" : "bg-zinc-200 "
                  )}
                />
              )}

              {/* Step Node Icon / Dot */}
              <div
                className={cn(
                  "relative z-10 w-7 h-7 rounded-full flex items-center justify-center shrink-0 border transition-all text-xs",
                  isCompleted &&
                  "bg-zinc-900 text-white border-zinc-900 dark:bg-zinc-100 dark:text-zinc-950 dark:border-zinc-100",
                  isActive &&
                  "bg-white text-zinc-900 border-zinc-900 ring-4 ring-zinc-100 dark:bg-zinc-950 dark:text-zinc-50 dark:border-zinc-100 dark:ring-zinc-800",
                  (!step.status || step.status === "pending") &&
                  "bg-zinc-50 text-zinc-400 border-zinc-200  dark:text-zinc-600 dark:border-zinc-800"
                )}
              >
                {isCompleted ? (
                  <Check className="w-3.5 h-3.5" />
                ) : step.icon ? (
                  <span className="[&_svg]:size-3">{step.icon}</span>
                ) : (
                  <span className="text-[11px] font-semibold">{idx + 1}</span>
                )}
              </div>

              {/* Step Content */}
              <div className="flex-1 min-w-0 pt-0.5">
                <div className="text-xs font-semibold text-zinc-900 dark:text-zinc-100 leading-snug">
                  {step.highlightText ? (
                    <>
                      <strong className="font-bold text-zinc-950 dark:text-white">
                        {step.highlightText}
                      </strong>{" "}
                      <span>{step.title}</span>
                    </>
                  ) : (
                    step.title
                  )}
                </div>
                {step.description && (
                  <p className="text-[11px] text-zinc-500 dark:text-zinc-400 m-0 mt-1 leading-relaxed">
                    {step.description}
                  </p>
                )}
              </div>
            </div>
          );
        })}
      </div>
    </div>
  );
}

export default TimelineStepFlow;
