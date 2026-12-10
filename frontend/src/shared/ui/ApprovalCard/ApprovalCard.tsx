import { useState } from "react";
import "./ApprovalCard.css";
import type {
  ApprovalCardProps,
  ApprovalQuestion,
  ApprovalQuestionOption,
  ApprovalSubmissionPayload,
  ApprovalValuesMap,
  QuestionAnswer,
} from "./ApprovalCard.types";

function getOptionMeta(opt: ApprovalQuestionOption | { label: string; value: string | number | boolean }): {
  label: string;
  value: string | number | boolean;
} {
  return {
    label: opt.label,
    value: opt.value !== undefined ? opt.value : opt.label,
  };
}

const CheckIcon = (
  <svg
    width="14"
    height="14"
    viewBox="0 0 24 24"
    fill="none"
    stroke="currentColor"
    strokeWidth="3"
    strokeLinecap="round"
    strokeLinejoin="round"
  >
    <path d="M20 6L9 17l-5-5" />
  </svg>
);

const UpArrowIcon = (
  <svg
    width="14"
    height="14"
    viewBox="0 0 24 24"
    fill="none"
    stroke="currentColor"
    strokeWidth="2.5"
    strokeLinecap="round"
    strokeLinejoin="round"
  >
    <path d="M12 19V5M5 12l7-7 7 7" />
  </svg>
);

const ChevronLeftIcon = (
  <svg
    width="13"
    height="13"
    viewBox="0 0 24 24"
    fill="none"
    stroke="currentColor"
    strokeWidth="2.4"
    strokeLinecap="round"
    strokeLinejoin="round"
  >
    <path d="M15 18l-6-6 6-6" />
  </svg>
);

const ChevronRightIcon = (
  <svg
    width="13"
    height="13"
    viewBox="0 0 24 24"
    fill="none"
    stroke="currentColor"
    strokeWidth="2.4"
    strokeLinecap="round"
    strokeLinejoin="round"
  >
    <path d="M9 6l6 6-6 6" />
  </svg>
);

export function ApprovalCard({
  questions = [],
  title,
  description,
  defaultOpen = true,
  open: controlledOpen,
  onOpenChange,
  onAnswersSubmit,
  onDismiss,
  successMessage = "Decisiones enviadas correctamente",
  resetKey,
  className = "",
  style,
}: ApprovalCardProps) {
  const [qi, setQi] = useState(0);
  const [answers, setAnswers] = useState<Record<number, number[]>>({});
  const [custom, setCustom] = useState<Record<number, string>>({});
  const [sent, setSent] = useState(false);
  const [internalOpen, setInternalOpen] = useState(defaultOpen);

  const isOpen = controlledOpen !== undefined ? controlledOpen : internalOpen;

  // If no questions are provided, render nothing
  if (!questions || questions.length === 0) {
    return null;
  }

  const questionIndex = Math.min(qi, questions.length - 1);
  const question: ApprovalQuestion = questions[questionIndex];
  const isLast = questionIndex === questions.length - 1;
  const selected = answers[questionIndex] ?? [];
  const hasCustom = Boolean(custom[questionIndex]?.trim());
  const hasAnswer = selected.length > 0 || hasCustom;

  const handleOpenChange = (nextOpen: boolean) => {
    if (controlledOpen === undefined) {
      setInternalOpen(nextOpen);
    }
    onOpenChange?.(nextOpen);
    if (!nextOpen) {
      onDismiss?.();
    }
  };

  const handleToggleOption = (index: number) => {
    const picked = answers[questionIndex] ?? [];
    let nextPicked: number[];

    if (question.type === "radio") {
      nextPicked = [index];
    } else {
      nextPicked = picked.includes(index)
        ? picked.filter((item) => item !== index)
        : [...picked, index];
    }

    const nextAnswers = { ...answers, [questionIndex]: nextPicked };
    setAnswers(nextAnswers);

    if (question.type === "radio") {
      setCustom((curr) => ({ ...curr, [questionIndex]: "" }));
    }
  };

  const handleCustomChange = (val: string) => {
    setCustom((curr) => ({ ...curr, [questionIndex]: val }));
    if (val && question.type === "radio") {
      setAnswers((curr) => ({ ...curr, [questionIndex]: [] }));
    }
  };

  const buildPayload = (): ApprovalSubmissionPayload => {
    const values: ApprovalValuesMap = {};

    const answersList: QuestionAnswer[] = questions.map((q, idx) => {
      const qId = q.id || `q_${idx}`;
      const selectedIdxs = answers[idx] ?? [];
      const optionMetas = q.options.map(getOptionMeta);

      const selectedVals = selectedIdxs.map((i) => optionMetas[i]?.value).filter((v) => v !== undefined);
      const selectedLabels = selectedIdxs.map((i) => optionMetas[i]?.label).filter(Boolean);
      const customTxt = custom[idx];

      if (customTxt) {
        values[qId] = customTxt;
      } else if (q.type === "radio") {
        values[qId] = selectedVals[0] !== undefined ? selectedVals[0] : "";
      } else {
        values[qId] = selectedVals;
      }

      return {
        questionIndex: idx,
        questionId: qId,
        questionText: q.q,
        selectedIndexes: selectedIdxs,
        selectedValues: selectedVals,
        selectedLabels: selectedLabels,
        customText: customTxt,
      };
    });

    return {
      values,
      rawValues: values,
      answers: answersList,
      answersByQuestionIndex: answers,
      customByQuestionIndex: custom,
    };
  };

  const handleAdvanceOrSubmit = () => {
    if (isLast) {
      setSent(true);
      const payload = buildPayload();
      onAnswersSubmit?.(payload);
    } else {
      setQi((curr) => Math.min(questions.length - 1, curr + 1));
    }
  };

  if (!isOpen) return null;

  return (
    <div
      key={resetKey ? String(resetKey) : undefined}
      className={`approval-card-root relative flex w-full max-w-[420px] flex-col rounded-2xl border border-soft bg-white p-5 font-sans shadow-md shadow-slate-900/5 ${className}`}
      style={style}
    >
      {/* Header Badge & Title */}
      <div className="flex items-start justify-between gap-3 pb-1">
        <div>
          <span className="text-xs font-bold tracking-wider text-placeholder-color uppercase">
            {title || `Paso ${questionIndex + 1} de ${questions.length}`}
          </span>
          <h4 className="mt-1 text-[13.5px] font-semibold leading-snug text-slate-800">
            {question.q}
          </h4>
          {description && (
            <p className="mt-0.5 text-xs text-slate-500">{description}</p>
          )}
        </div>

        {/* Close button */}
        <button
          type="button"
          aria-label="Cerrar"
          onClick={() => handleOpenChange(false)}
          className="flex size-6 shrink-0 items-center justify-center rounded-full text-placeholder-color transition-colors hover:bg-muted hover:text-slate-700 cursor-pointer border-none bg-transparent p-0 m-0"
        >
          <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.2">
            <path d="M18 6L6 18M6 6l12 12" />
          </svg>
        </button>
      </div>

      {/* Options List */}
      <div className="mt-3 flex flex-col gap-2">
        {sent ? (
          <div className="flex items-center gap-2.5 rounded-xl bg-emerald-50 p-3.5 text-emerald-800">
            <span className="flex size-5 shrink-0 items-center justify-center rounded-full bg-emerald-600 text-white">
              {CheckIcon}
            </span>
            <span className="text-xs font-medium">{successMessage}</span>
          </div>
        ) : (
          <>
            {question.options.map((optItem, i) => {
              const { label } = getOptionMeta(optItem);
              const isSelected = selected.includes(i);

              return (
                <button
                  key={label + i}
                  type="button"
                  onClick={() => handleToggleOption(i)}
                  className={`flex w-full items-center gap-3 rounded-xl border p-2.5 text-left transition-all duration-150 cursor-pointer border-none ${isSelected
                    ? "border-slate-800 bg-slate-50/90 ring-1 ring-slate-800/10 text-slate-900 font-medium"
                    : "border-slate-200/80 bg-white hover:bg-slate-50 text-slate-700 font-normal"
                    }`}
                  style={{
                    borderWidth: "1px",
                    borderStyle: "solid",
                    borderColor: isSelected ? "#0f172a" : "#e2e8f0",
                  }}
                >
                  {/* Circle / Radio selector */}
                  <span
                    className={`flex size-4 shrink-0 items-center justify-center rounded-full transition-colors ${isSelected
                      ? "bg-slate-900 text-white"
                      : "border border-slate-300 bg-transparent"
                      }`}
                  >
                    {isSelected && (
                      <span className="size-1.5 rounded-full bg-white" />
                    )}
                  </span>

                  <span className="text-[12.5px] leading-tight">{label}</span>
                </button>
              );
            })}

            {/* Custom Input */}
            {question.allowCustomInput && (
              <input
                value={custom[questionIndex] || ""}
                onChange={(e) => handleCustomChange(e.target.value)}
                placeholder={
                  question.customInputPlaceholder ||
                  "Escribir respuesta personalizada..."
                }
                className="w-full rounded-xl border border-slate-200/80 bg-white px-3 py-2 text-md text-slate-800 placeholder:text-placeholder-color outline-none transition-colors focus:border-slate-400"
              />
            )}
          </>
        )}
      </div>

      {/* ─── SLEEK MINIMALIST FOOTER NAVIGATION ─── */}
      <div className="mt-4 flex items-center justify-between border-t border-soft pt-3">
        {/* Left: Compact Step Pager (< ● ○ ○ >) */}
        <div className="flex items-center gap-1.5">
          {/* Previous Chevron */}
          <button
            type="button"
            aria-label="Paso anterior"
            disabled={questionIndex === 0 || sent}
            onClick={() => setQi((curr) => Math.max(0, curr - 1))}
            className="flex size-6 items-center justify-center rounded-full text-placeholder-color transition-colors enabled:hover:bg-muted enabled:hover:text-slate-800 disabled:opacity-20 cursor-pointer border-none bg-transparent p-0 m-0"
          >
            {ChevronLeftIcon}
          </button>

          {/* Minimal Step Dots */}
          <div className="flex items-center gap-1 px-1">
            {questions.map((_, i) => {
              const isCurrent = i === questionIndex;
              const isPassed = i < questionIndex || sent;

              return (
                <button
                  key={i}
                  type="button"
                  aria-label={`Ir al paso ${i + 1}`}
                  disabled={sent}
                  onClick={() => setQi(i)}
                  className="flex size-4 items-center justify-center border-none bg-transparent p-0 m-0 cursor-pointer"
                >
                  <span
                    className={`rounded-full transition-all duration-200 ${isCurrent && !sent
                      ? "size-2.5 bg-slate-900 ring-2 ring-slate-900/20"
                      : isPassed
                        ? "size-2 bg-slate-700"
                        : "size-2 bg-slate-300 hover:bg-slate-400"
                      }`}
                  />
                </button>
              );
            })}
          </div>

          {/* Next Chevron */}
          <button
            type="button"
            aria-label="Paso siguiente"
            disabled={isLast || sent}
            onClick={() => setQi((curr) => Math.min(questions.length - 1, curr + 1))}
            className="flex size-6 items-center justify-center rounded-full text-placeholder-color transition-colors enabled:hover:bg-muted enabled:hover:text-slate-800 disabled:opacity-20 cursor-pointer border-none bg-transparent p-0 m-0"
          >
            {ChevronRightIcon}
          </button>
        </div>

        {/* Right: Advance / Submit Action */}
        {!sent && (
          <div>
            {isLast ? (
              <button
                type="button"
                disabled={!hasAnswer}
                onClick={handleAdvanceOrSubmit}
                className={`flex h-7.5 items-center gap-1.5 rounded-lg px-3 text-md font-medium transition-all duration-150 border-none cursor-pointer active:scale-95 ${hasAnswer
                  ? "bg-slate-900 text-white shadow-xs hover:bg-slate-800"
                  : "bg-muted text-placeholder-color cursor-not-allowed opacity-60"
                  }`}
              >
                <span>Enviar</span>
                {CheckIcon}
              </button>
            ) : (
              <button
                type="button"
                aria-label="Siguiente paso"
                disabled={!hasAnswer}
                onClick={handleAdvanceOrSubmit}
                className={`flex size-7.5 items-center justify-center rounded-lg transition-all duration-150 border-none cursor-pointer active:scale-95 ${hasAnswer
                  ? "bg-slate-900 text-white shadow-xs hover:bg-slate-800"
                  : "bg-muted text-placeholder-color cursor-not-allowed opacity-60"
                  }`}
              >
                {UpArrowIcon}
              </button>
            )}
          </div>
        )}
      </div>
    </div>
  );
}

export default ApprovalCard;
