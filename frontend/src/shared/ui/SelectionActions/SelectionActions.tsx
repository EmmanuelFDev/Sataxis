import React, {
  useCallback,
  useEffect,
  useRef,
  useState,
} from "react";
import { AnimatePresence, motion } from "framer-motion";
import { FloatingContainer } from "@/shared/ui/FloatingContainer";
import "./SelectionActions.css";
import type {
  SelectionActionOption,
  SelectionActionsMode,
  SelectionActionsProps,
} from "./SelectionActions.types";

const CheckIcon = (
  <svg
    width="13"
    height="13"
    viewBox="0 0 24 24"
    fill="none"
    stroke="currentColor"
    strokeWidth="3"
    strokeLinecap="round"
    strokeLinejoin="round"
    className="shrink-0"
  >
    <path d="M20 6L9 17l-5-5" />
  </svg>
);

const CloseIcon = (
  <svg
    width="13"
    height="13"
    viewBox="0 0 24 24"
    fill="none"
    stroke="currentColor"
    strokeWidth="2.5"
    strokeLinecap="round"
    strokeLinejoin="round"
    className="shrink-0"
  >
    <path d="M18 6L6 18M6 6l12 12" />
  </svg>
);

const RetryIcon = (
  <svg
    width="13"
    height="13"
    viewBox="0 0 24 24"
    fill="none"
    stroke="currentColor"
    strokeWidth="2.4"
    strokeLinecap="round"
    strokeLinejoin="round"
    className="shrink-0"
  >
    <path d="M21 12a9 9 0 1 1-2.64-6.36M21 3v6h-6" />
  </svg>
);

const ChevronIcon = (
  <svg
    width="13"
    height="13"
    viewBox="0 0 24 24"
    fill="none"
    stroke="currentColor"
    strokeWidth="2.2"
    strokeLinecap="round"
    strokeLinejoin="round"
    className="shrink-0"
  >
    <path d="M9 18l6-6-6-6" />
  </svg>
);

const SendIcon = (
  <svg
    width="14"
    height="14"
    viewBox="0 0 24 24"
    fill="none"
    stroke="currentColor"
    strokeWidth="2.5"
    strokeLinecap="round"
    strokeLinejoin="round"
    className="shrink-0"
  >
    <path d="M12 19V5M5 12l7-7 7 7" />
  </svg>
);

export function SelectionActions({
  trigger,
  children,
  leadSlot,
  actions = [],
  moreActions = [],
  open: controlledOpen,
  defaultOpen = true,
  onOpenChange,
  allowPromptInput,
  promptPlaceholder = "Describe edits",
  onSubmitPrompt,
  mode: controlledMode,
  onModeChange,
  align = "center",
  placement = "bottom",
  floatingPosition,
  offset = 24,
  zIndex = 9999,
  className = "",
  style,
}: SelectionActionsProps) {
  const [internalOpen, setInternalOpen] = useState(defaultOpen);
  const isOpen = controlledOpen !== undefined ? controlledOpen : internalOpen;

  const [internalMode, setInternalMode] = useState<SelectionActionsMode>("idle");
  const currentMode = controlledMode !== undefined ? controlledMode : internalMode;

  const [activeAction, setActiveAction] = useState<SelectionActionOption | null>(null);
  const [prompt, setPrompt] = useState("");
  const [expanded, setExpanded] = useState(false);

  const containerRef = useRef<HTMLDivElement>(null);

  // Input is only active if explicitly enabled or an onSubmitPrompt handler is passed
  const showInput = allowPromptInput ?? Boolean(onSubmitPrompt);

  const handleOpenChange = useCallback(
    (next: boolean) => {
      if (controlledOpen === undefined) {
        setInternalOpen(next);
      }
      onOpenChange?.(next);
      if (!next) {
        setInternalMode("idle");
        setActiveAction(null);
        setExpanded(false);
      }
    },
    [controlledOpen, onOpenChange]
  );

  const setMode = useCallback(
    (newMode: SelectionActionsMode) => {
      if (controlledMode === undefined) {
        setInternalMode(newMode);
      }
      onModeChange?.(newMode);
    },
    [controlledMode, onModeChange]
  );

  // Close when clicking outside
  useEffect(() => {
    if (!isOpen) return;
    const handleClickOutside = (e: MouseEvent) => {
      if (
        containerRef.current &&
        !containerRef.current.contains(e.target as Node)
      ) {
        handleOpenChange(false);
      }
    };
    document.addEventListener("mousedown", handleClickOutside);
    return () => document.removeEventListener("mousedown", handleClickOutside);
  }, [isOpen, handleOpenChange]);

  // Close on Escape key
  useEffect(() => {
    if (!isOpen) return;
    const handleKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        if (currentMode === "confirmation") {
          setMode("idle");
          setActiveAction(null);
        } else {
          handleOpenChange(false);
        }
      }
    };
    window.addEventListener("keydown", handleKeyDown);
    return () => window.removeEventListener("keydown", handleKeyDown);
  }, [isOpen, currentMode, handleOpenChange, setMode]);

  const handleTriggerClick = (e: React.MouseEvent) => {
    e.stopPropagation();
    handleOpenChange(!isOpen);
  };

  const handleActionClick = (act: SelectionActionOption) => {
    if (act.requiresConfirmation) {
      setActiveAction(act);
      setMode("confirmation");
    } else {
      act.onClick?.();
    }
  };

  const handleConfirm = () => {
    if (activeAction) {
      activeAction.onConfirm?.();
      activeAction.onClick?.();
    }
    setMode("idle");
    setActiveAction(null);
  };

  const handleDiscard = () => {
    activeAction?.onDiscard?.();
    setMode("idle");
    setActiveAction(null);
  };

  const handleRetry = () => {
    activeAction?.onRetry?.();
  };

  const handlePromptSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    if (!prompt.trim()) return;
    onSubmitPrompt?.(prompt.trim());
    setPrompt("");
  };

  const alignClasses =
    align === "center"
      ? "left-1/2 -translate-x-1/2"
      : align === "start"
        ? "left-0"
        : "right-0";

  const placementClasses =
    placement === "bottom" ? "top-full mt-2" : "bottom-full mb-2";

  const triggerNode = trigger || children;

  const actionBarContent = (
    <div
      className="flex h-9 w-max max-w-[calc(100vw-32px)] items-center rounded-full border border-slate-200/80 bg-white/95 p-1 px-0.5 font-sans shadow-md shadow-slate-900/5 select-none"
      style={{
        transition: "all 240ms cubic-bezier(0.23,1,0.32,1)",
      }}
    >
      {/* VIEW A: CONFIRMATION STATE (✓ Keep   × Discard  |  ↻ Retry) */}
      {currentMode === "confirmation" ? (
        <div className="flex items-center gap-1 whitespace-nowrap">
          {/* High Contrast Solid Pill */}
          <button
            type="button"
            onClick={handleConfirm}
            className="inline-flex h-7 shrink-0 items-center gap-1.5 rounded-full bg-slate-900 px-3 text-[12.5px] font-medium text-white shadow-xs transition-all duration-150 hover:bg-slate-800 active:scale-95 cursor-pointer border-none"
          >
            {CheckIcon}
            <span>{activeAction?.confirmLabel || "Keep"}</span>
          </button>

          {/* Minimalist Discard Text Button */}
          <button
            type="button"
            onClick={handleDiscard}
            className="inline-flex h-7 shrink-0 items-center gap-1.5 rounded-full bg-transparent px-2.5 text-[12.5px] font-normal text-slate-700 transition-all duration-150 hover:bg-muted active:scale-95 cursor-pointer border-none"
          >
            {CloseIcon}
            <span>{activeAction?.discardLabel || "Discard"}</span>
          </button>

          {/* Divider */}
          <span className="mx-0.5 h-3.5 w-px shrink-0 bg-slate-200" />

          {/* Minimalist Retry Button */}
          <button
            type="button"
            aria-label="Reintentar"
            onClick={handleRetry}
            className="flex size-7 shrink-0 items-center justify-center rounded-full bg-transparent text-placeholder-color transition-all duration-150 hover:bg-muted hover:text-slate-800 active:scale-95 cursor-pointer border-none"
          >
            {RetryIcon}
          </button>
        </div>
      ) : (
        /* VIEW B: IDLE STATE */
        <div className="flex items-center gap-0.5 whitespace-nowrap">
          {/* Optional Lead Slot (e.g. Selection Counter & Clear button) */}
          {leadSlot && (
            <>
              <div className="flex items-center shrink-0 pr-1">
                {leadSlot}
              </div>
              <span className="mx-1 h-3.5 w-px shrink-0 bg-slate-200 dark:bg-slate-700" />
            </>
          )}

          {/* Minimalist Unstyled Prompt Input (Only rendered if option is provided) */}
          {showInput && (
            <>
              <form
                onSubmit={handlePromptSubmit}
                className="flex h-7 items-center pl-1.5 pr-0.5"
              >
                <input
                  value={prompt}
                  onChange={(e) => setPrompt(e.target.value)}
                  placeholder={promptPlaceholder}
                  aria-label="Describir edición"
                  className="w-32 md:w-44 bg-transparent text-[12.5px] text-slate-800 placeholder:text-placeholder-color outline-none border-none"
                />
                {prompt.trim() && (
                  <button
                    type="submit"
                    aria-label="Enviar instrucción"
                    className="flex size-6 shrink-0 items-center justify-center rounded-full bg-slate-900 text-white transition-transform duration-150 hover:bg-slate-800 active:scale-95 cursor-pointer shadow-xs border-none"
                  >
                    {SendIcon}
                  </button>
                )}
              </form>

              {actions.length > 0 && (
                <span className="mx-0.5 h-3.5 w-px shrink-0 bg-slate-200" />
              )}
            </>
          )}

          {/* Minimalist Action Buttons (Transparent by default, rounded on hover) */}
          <div className="flex items-center gap-0.5">
            {actions.map((act) => {
              const isContrast = act.isPrimary;
              return (
                <button
                  key={act.id}
                  type="button"
                  onClick={() => handleActionClick(act)}
                  className={`inline-flex h-7 shrink-0 items-center gap-1.5 rounded-full px-2.5 text-[12.5px] transition-all duration-150 active:scale-[0.96] cursor-pointer border-none whitespace-nowrap ${isContrast
                    ? "bg-slate-900 text-white font-medium shadow-xs hover:bg-slate-800"
                    : "bg-transparent text-slate-700 font-normal hover:bg-muted"
                    }`}
                >
                  {act.icon && (
                    <span className="shrink-0 flex items-center justify-center">
                      {act.icon}
                    </span>
                  )}
                  <span>{act.label}</span>
                </button>
              );
            })}
          </div>

          {/* Expandable More Actions */}
          {moreActions.length > 0 && (
            <>
              <div
                className="flex items-center gap-0.5 overflow-hidden transition-all duration-300"
                style={{
                  maxWidth: expanded ? 400 : 0,
                  opacity: expanded ? 1 : 0,
                  marginLeft: expanded ? 2 : 0,
                }}
              >
                {moreActions.map((act) => (
                  <button
                    key={act.id}
                    type="button"
                    onClick={() => handleActionClick(act)}
                    className="inline-flex h-7 shrink-0 items-center gap-1.5 rounded-full bg-transparent px-2.5 text-[12.5px] font-normal text-slate-700 transition-all duration-150 hover:bg-muted active:scale-[0.96] cursor-pointer border-none whitespace-nowrap"
                  >
                    {act.icon && <span>{act.icon}</span>}
                    <span>{act.label}</span>
                  </button>
                ))}
              </div>

              <span className="mx-0.5 h-3.5 w-px shrink-0 bg-slate-200" />

              <button
                type="button"
                aria-label={expanded ? "Menos opciones" : "Más opciones"}
                onClick={() => setExpanded((prev) => !prev)}
                className="flex size-7 shrink-0 items-center justify-center rounded-full bg-transparent text-placeholder-color transition-colors duration-150 hover:bg-muted hover:text-slate-800 active:scale-95 cursor-pointer border-none"
              >
                <span
                  className="flex transition-transform duration-300"
                  style={{
                    transform: expanded ? "rotate(180deg)" : "rotate(0deg)",
                  }}
                >
                  {ChevronIcon}
                </span>
              </button>
            </>
          )}
        </div>
      )}
    </div>
  );

  return (
    <div
      ref={containerRef}
      className={`relative inline-flex flex-col items-center ${className}`}
      style={style}
    >
      {/* 1. Trigger Node */}
      {triggerNode && (
        <div
          onClick={handleTriggerClick}
          className="inline-flex cursor-pointer select-none"
        >
          {triggerNode}
        </div>
      )}

      {/* 2. FloatingContainer or Relative Action Bar */}
      {floatingPosition ? (
        <FloatingContainer
          open={isOpen}
          position={floatingPosition}
          offset={offset}
          zIndex={zIndex}
          className="pointer-events-auto"
        >
          {actionBarContent}
        </FloatingContainer>
      ) : (
        <AnimatePresence>
          {isOpen && (
            <motion.div
              className={`absolute z-50 ${alignClasses} ${placementClasses}`}
              initial={{
                opacity: 0,
                scale: 0.94,
                y: placement === "bottom" ? -10 : 10,
              }}
              animate={{ opacity: 1, scale: 1, y: 0 }}
              exit={{
                opacity: 0,
                scale: 0.94,
                y: placement === "bottom" ? -8 : 8,
                transition: { duration: 0.14 },
              }}
              transition={{
                type: "spring",
                stiffness: 450,
                damping: 28,
                mass: 0.8,
              }}
            >
              {actionBarContent}
            </motion.div>
          )}
        </AnimatePresence>
      )}
    </div>
  );
}

export default SelectionActions;
