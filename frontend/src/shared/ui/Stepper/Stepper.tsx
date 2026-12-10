import { cn } from '@/lib/utils';
import { Accordion } from '@/shared/ui/Accordion';
import { Pill } from '@/shared/ui/Pill/Pill';
import { AlertCircle, ArrowLeft, ArrowRight, Check } from 'lucide-react';
import React, { Children, isValidElement, useState, type ReactNode, type RefObject } from 'react';
import { type WizardStepProps } from './WizardStep';

export interface StepItem {
  id: string | number;
  title: string;
  description?: string;
  icon?: ReactNode;
  badge?: ReactNode;
  optional?: boolean;
  /** Estado explícito de completado (muestra check ✓ si es true) */
  completed?: boolean;
  content?: ReactNode;
  /** ID del elemento en el DOM para scroll automático cuando se usa como índice de página */
  targetId?: string;
}

export type StepState = 'completed' | 'active' | 'pending' | 'error';

export interface StepperProps {
  /** Lista de pasos */
  steps: StepItem[];
  /** Índice del paso activo (0-indexed) */
  activeStep?: number;
  /** Callback al hacer clic en un paso */
  onStepClick?: (stepIndex: number, step: StepItem) => void;
  /** Permitir hacer clic en pasos */
  clickable?: boolean;
  /** Orientación del stepper */
  orientation?: 'horizontal' | 'vertical';
  /** Variante visual: 'default' (círculos y líneas), 'pills' (tags compactos) o 'index' (TOC lateral de navegación) */
  variant?: 'default' | 'pills' | 'index';
  /** Índices de pasos con error */
  errorSteps?: number[];
  /** Si debe hacer scroll automático hacia el `targetId` al hacer clic */
  scrollToTarget?: boolean;
  /** Referencia opcional al contenedor scrolleable padre para sincronización bidireccional */
  scrollContainerRef?: RefObject<HTMLElement | null>;
  /** Clases CSS adicionales */
  className?: string;
}

/**
 * Componente Stepper: Indicador visual y navegador de progreso / índice de scroll.
 */
export function Stepper({
  steps,
  activeStep = 0,
  onStepClick,
  clickable = true,
  orientation = 'horizontal',
  variant = 'default',
  errorSteps = [],
  scrollToTarget = false,
  scrollContainerRef,
  className,
}: StepperProps) {
  const isVertical = orientation === 'vertical' || variant === 'index';

  const getStepState = (index: number, step?: StepItem): StepState => {
    if (errorSteps.includes(index)) return 'error';
    if (index === activeStep) return 'active';
    if (step?.completed || index < activeStep) return 'completed';
    return 'pending';
  };

  const handleItemClick = (index: number, step: StepItem) => {
    if (!clickable) return;

    const targetId = step.targetId || `wizard-step-${step.id}`;
    if (scrollToTarget) {
      const el = document.getElementById(targetId);
      const container = scrollContainerRef?.current;

      if (el) {
        if (container) {
          const elTop = el.offsetTop - container.offsetTop;
          container.scrollTo({ top: Math.max(0, elTop - 12), behavior: 'smooth' });
        } else {
          el.scrollIntoView({ behavior: 'smooth', block: 'start' });
        }
      }
    }

    onStepClick?.(index, step);
  };

  /* ── Variante 1: Index / Table of Contents Lateral ── */
  if (variant === 'index') {
    return (
      <nav aria-label="Índice de secciones" className={cn('flex flex-col gap-1 w-full select-none', className)}>
        {steps.map((step, index) => {
          const state = getStepState(index, step);
          const isCurrentActive = index === activeStep;

          return (
            <button
              key={String(step.id)}
              type="button"
              onClick={() => handleItemClick(index, step)}
              className={cn(
                'flex items-center gap-2.5 px-2.5 py-1.5 rounded-lg text-left text-xs border-none bg-transparent cursor-pointer group transition-colors',
                isCurrentActive
                  ? 'bg-zinc-100  text-primary-color font-bold shadow-xs'
                  : 'text-secondary-color hover:text-primary-color hover:bg-zinc-50 dark:hover:bg-zinc-800/50'
              )}
            >
              <div
                className={cn(
                  'size-5 rounded-full grid place-items-center text-[10px] font-bold shrink-0',
                  state === 'completed' && 'bg-zinc-900 text-white dark:bg-zinc-100 dark:text-zinc-900',
                  state === 'active' && 'bg-zinc-900 text-white dark:bg-zinc-100 dark:text-zinc-900 ring-2 ring-zinc-300 dark:ring-zinc-700',
                  state === 'pending' && 'bg-zinc-200  text-zinc-700 dark:text-zinc-300 border border-soft'
                )}
              >
                <span className="inline-flex items-center justify-center leading-none text-center select-none translate-y-[0.5px] tabular-nums">
                  {state === 'completed' ? <Check className="size-2.5 stroke-[3] text-white dark:text-zinc-900" /> : index + 1}
                </span>
              </div>

              <span className="truncate flex-1 font-medium">{step.title}</span>
            </button>
          );
        })}
      </nav>
    );
  }

  /* ── Variante 2: Stepper Horizontal / Vertical Estándar ── */
  return (
    <div
      className={cn(
        'w-full select-none',
        isVertical ? 'flex flex-col gap-2' : 'flex items-center justify-between gap-2',
        className
      )}
    >
      {steps.map((step, index) => {
        const state = getStepState(index, step);
        const isLast = index === steps.length - 1;
        const isStepClickable = clickable;

        const circleNode = (
          <div
            className={cn(
              'size-7 rounded-full flex items-center justify-center text-xs font-bold shrink-0 relative z-10 select-none text-center',
              state === 'completed' &&
              'bg-zinc-900 text-white dark:bg-zinc-100 dark:text-zinc-900 shadow-sm',
              state === 'active' &&
              'bg-zinc-900 text-white dark:bg-zinc-100 dark:text-zinc-900 ring-4 ring-zinc-200 dark:ring-zinc-800 shadow-md',
              state === 'pending' &&
              'bg-zinc-100  text-zinc-700 dark:text-zinc-300 border border-soft',
              state === 'error' &&
              'bg-red-500 text-white shadow-sm'
            )}
          >
            {state === 'completed' ? (
              <Check className="size-3.5 stroke-[2.5] text-white dark:text-zinc-900 shrink-0" />
            ) : state === 'error' ? (
              <AlertCircle className="size-3.5 text-white shrink-0" />
            ) : (
              <span className="inline-flex items-center justify-center leading-none text-center select-none translate-y-[0.5px] tabular-nums">
                {index + 1}
              </span>
            )}
          </div>
        );

        return (
          <React.Fragment key={String(step.id)}>
            <div
              onClick={() => handleItemClick(index, step)}
              className={cn(
                'flex items-center gap-3',
                isVertical ? 'w-full' : 'flex-1 min-w-0',
                isStepClickable ? 'cursor-pointer' : 'cursor-default',
                state === 'pending' && 'opacity-70 hover:opacity-100'
              )}
            >
              {circleNode}

              <div className="flex flex-col min-w-0 truncate">
                <div className="flex items-center gap-1.5 truncate">
                  <span
                    className={cn(
                      'text-xs truncate leading-tight',
                      state === 'active' ? 'font-bold text-primary-color' : 'font-medium text-secondary-color'
                    )}
                  >
                    {step.title}
                  </span>
                  {step.optional && (
                    <span className="text-[10px] text-zinc-400 font-normal select-none">
                      (Opcional)
                    </span>
                  )}
                </div>
                {step.description && (
                  <span className="text-[11px] text-secondary-color truncate font-normal leading-tight mt-0.5">
                    {step.description}
                  </span>
                )}
              </div>
            </div>

            {!isLast && (
              <div
                className={cn(
                  isVertical
                    ? 'w-0.5 h-6 ml-3.5 bg-[var(--border-soft)] my-0.5'
                    : 'flex-1 h-0.5 min-w-[24px] mx-2 bg-[var(--border-soft)]',
                  index < activeStep && 'bg-zinc-900 dark:bg-zinc-100'
                )}
              />
            )}
          </React.Fragment>
        );
      })}
    </div>
  );
}

export interface WizardProps {
  /** Pasos declarativos o lista de StepItem */
  steps?: StepItem[];
  /** Paso activo inicial (0-indexed) */
  defaultStep?: number;
  /** Paso activo controlado */
  activeStep?: number;
  /** Callback al cambiar de paso */
  onStepChange?: (stepIndex: number) => void;
  /** Modalidad visual:
   * - 'timeline': Pasos verticales continuos con `<Accordion />` y círculos conectores intermedios.
   * - 'horizontal': Barra superior clásica con botones "Anterior / Siguiente".
   */
  orientation?: 'timeline' | 'horizontal';
  /** Si debe mostrar los círculos numéricos en los conectores entre pasos en timeline (por defecto true) */
  showConnectorNumbers?: boolean;
  /** Si debe mostrar la línea conectora entre pasos en timeline (por defecto true) */
  showConnectorLine?: boolean;
  /** Callback al completar todos los pasos */
  onComplete?: () => void;
  /** Callback de validación opcional antes de avanzar al siguiente paso. Si retorna false, se detiene el avance */
  onBeforeNext?: (currentStepIndex: number, currentStep: StepItem) => boolean | Promise<boolean>;
  /** Texto del botón finalizar en modo horizontal */
  finishLabel?: string;
  /** Muestra la acción final del asistente */
  showFinish?: boolean;
  /** Deshabilita la acción final mientras existe un bloqueo temporal */
  finishDisabled?: boolean;
  /** Acciones adicionales en la botonera de navegación (ej. botón Previsualizar Universo) */
  extraActions?: ReactNode;
  /** Componentes `<WizardStep />` declarativos como children */
  children?: ReactNode;
  /** Clases CSS adicionales */
  className?: string;
}

export interface WizardRef {
  /** Abre un paso específico por índice (0-based) o por ID de paso */
  openStep: (indexOrId: number | string) => void;
  /** Cierra un paso específico por índice o por ID */
  closeStep: (indexOrId: number | string) => void;
  /** Alterna la apertura/cierre de un paso */
  toggleStep: (indexOrId: number | string) => void;
  /** Desplaza la vista suavemente hasta la cabecera del paso */
  scrollToStep: (indexOrId: number | string) => void;
  /** Abre el paso y desplaza la vista hasta él con foco */
  goToStep: (indexOrId: number | string) => void;
  /** Despliega todos los pasos en modo timeline */
  expandAll: () => void;
  /** Colapsa todos los pasos en modo timeline */
  collapseAll: () => void;
}

/**
 * Componente Wizard Enterprise:
 * 1. Timeline Simétrico (Cada paso tiene su número [1], [2], [3], [4] en su cabecera y círculos conectores con centro blanco).
 * 2. Horizontal Clásico (Barra superior con checks en pasos completados y panel único).
 * Soporta ref (WizardRef) para control imperativo y navegación reactiva/validaciones.
 */
export const Wizard = React.forwardRef<WizardRef, WizardProps>(function Wizard(
  {
    steps: propSteps,
    defaultStep = 0,
    activeStep: controlledStep,
    onStepChange,
    orientation = 'timeline',
    showConnectorNumbers = true,
    showConnectorLine = true,
    onComplete,
    onBeforeNext,
    finishLabel = 'Finalizar',
    showFinish = true,
    finishDisabled = false,
    extraActions,
    children,
    className,
  }: WizardProps,
  ref
) {
  const resolvedSteps: StepItem[] = React.useMemo(() => {
    if (propSteps && propSteps.length > 0) return propSteps;

    const extracted: StepItem[] = [];
    Children.forEach(children, (child) => {
      if (isValidElement<WizardStepProps>(child)) {
        extracted.push({
          id: child.props.id,
          title: child.props.title,
          description: child.props.description,
          icon: child.props.icon,
          badge: child.props.badge,
          optional: child.props.optional,
          completed: child.props.completed,
          content: child.props.children,
          targetId: `wizard-step-${child.props.id}`,
        });
      }
    });
    return extracted;
  }, [propSteps, children]);

  const isControlled = controlledStep !== undefined;
  const [uncontrolledStep, setUncontrolledStep] = useState(defaultStep);
  const currentStep = isControlled ? controlledStep : uncontrolledStep;

  // Por defecto todos los pasos están abiertos para scroll continuo
  const [collapsedSteps, setCollapsedSteps] = useState<Set<number>>(new Set());

  const resolveStepIndex = (indexOrId: number | string): number => {
    if (typeof indexOrId === 'number') return indexOrId;
    return resolvedSteps.findIndex((s) => String(s.id) === String(indexOrId));
  };

  const toggleCollapse = (index: number) => {
    setCollapsedSteps((prev) => {
      const next = new Set(prev);
      if (next.has(index)) {
        next.delete(index);
      } else {
        next.add(index);
      }
      return next;
    });
  };

  const setStep = (nextIdx: number) => {
    if (!isControlled) {
      setUncontrolledStep(nextIdx);
    }
    setCollapsedSteps((prev) => {
      if (prev.has(nextIdx)) {
        const next = new Set(prev);
        next.delete(nextIdx);
        return next;
      }
      return prev;
    });
    onStepChange?.(nextIdx);
  };

  React.useImperativeHandle(ref, () => ({
    openStep(indexOrId) {
      const idx = resolveStepIndex(indexOrId);
      if (idx < 0 || idx >= resolvedSteps.length) return;
      if (orientation === 'timeline') {
        setCollapsedSteps((prev) => {
          const next = new Set(prev);
          next.delete(idx);
          return next;
        });
      } else {
        setStep(idx);
      }
    },
    closeStep(indexOrId) {
      const idx = resolveStepIndex(indexOrId);
      if (idx < 0 || idx >= resolvedSteps.length) return;
      if (orientation === 'timeline') {
        setCollapsedSteps((prev) => new Set(prev).add(idx));
      }
    },
    toggleStep(indexOrId) {
      const idx = resolveStepIndex(indexOrId);
      if (idx < 0 || idx >= resolvedSteps.length) return;
      toggleCollapse(idx);
    },
    scrollToStep(indexOrId) {
      const idx = resolveStepIndex(indexOrId);
      if (idx < 0 || idx >= resolvedSteps.length) return;
      const step = resolvedSteps[idx];
      const domId = step?.targetId || `wizard-step-${step?.id}`;
      const el = document.getElementById(domId);
      if (el) {
        el.scrollIntoView({ behavior: 'smooth', block: 'start' });
      }
    },
    goToStep(indexOrId) {
      const idx = resolveStepIndex(indexOrId);
      if (idx < 0 || idx >= resolvedSteps.length) return;
      if (orientation === 'timeline') {
        setCollapsedSteps((prev) => {
          const next = new Set(prev);
          next.delete(idx);
          return next;
        });
      } else {
        setStep(idx);
      }
      setTimeout(() => {
        const step = resolvedSteps[idx];
        const domId = step?.targetId || `wizard-step-${step?.id}`;
        const el = document.getElementById(domId);
        if (el) {
          el.scrollIntoView({ behavior: 'smooth', block: 'start' });
        }
      }, 50);
    },
    expandAll() {
      setCollapsedSteps(new Set());
    },
    collapseAll() {
      setCollapsedSteps(new Set(resolvedSteps.map((_, i) => i)));
    },
  }));

  const isFirst = currentStep === 0;
  const isLast = currentStep === resolvedSteps.length - 1;
  const activeStepItem = resolvedSteps[currentStep];

  const handleStepClick = async (nextIdx: number) => {
    if (nextIdx > currentStep && onBeforeNext) {
      const canProceed = await onBeforeNext(currentStep, activeStepItem);
      if (!canProceed) return;
    }
    setStep(nextIdx);
  };

  const handleNext = async () => {
    if (onBeforeNext) {
      const canProceed = await onBeforeNext(currentStep, activeStepItem);
      if (!canProceed) return;
    }
    if (isLast) {
      onComplete?.();
    } else {
      setStep(currentStep + 1);
    }
  };

  const handlePrev = () => {
    if (!isFirst) {
      setStep(currentStep - 1);
    }
  };

  /* ─────────────────────────────────────────────────────────────
     Modalidad 1: TIMELINE VERTICAL CONTINUO (Círculo blanco con número centrado exacto)
     ───────────────────────────────────────────────────────────── */
  if (orientation === 'timeline') {
    return (
      <div className={cn('flex flex-col gap-0 w-full', className)}>
        {resolvedSteps.map((step, index) => {
          const isStepFirst = index === 0;
          const isCollapsed = collapsedSteps.has(index);
          const domId = step.targetId || `wizard-step-${step.id}`;

          return (
            <React.Fragment key={String(step.id)}>
              {/* Conector / Nodo Numérico Previo al Paso */}
              {showConnectorLine && (
                <div className={cn(
                  'flex flex-col items-center justify-center select-none',
                  isStepFirst ? 'mb-0' : '-my-1 py-1'
                )}>
                  {showConnectorNumbers ? (
                    <>
                      {!isStepFirst && <div className="w-0.5 h-3 bg-[var(--border-soft)]" />}
                      <div className="size-6 rounded-full bg-zinc-100  border border-soft flex items-center justify-center text-[11px] font-bold text-primary-color select-none shadow-2xs text-center">
                        <span className="inline-flex items-center justify-center leading-none text-center select-none translate-y-[0.5px] tabular-nums">
                          {index + 1}
                        </span>
                      </div>
                      <div className="w-0.5 h-3 bg-[var(--border-soft)]" />
                    </>
                  ) : (
                    <div className="w-0.5 h-6 bg-[var(--border-soft)]" />
                  )}
                </div>
              )}

              <Accordion
                id={domId}
                number={index + 1}
                title={step.title}
                description={step.description}
                icon={step.icon}
                badge={step.badge}
                active={false}
                completed={false}
                optional={step.optional}
                isOpen={!isCollapsed}
                onToggle={() => toggleCollapse(index)}
              >
                {step.content}
              </Accordion>
            </React.Fragment>
          );
        })}

        {/* Botonera de Finalización en Modo Timeline */}
        {((showFinish && onComplete) || extraActions) && (
          <div className="flex items-center justify-end gap-3 p-4 rounded-xl border border-soft bg-white  shadow-sm mt-8">
            {extraActions}
            {showFinish && onComplete && (
              <button
                type="button"
                onClick={onComplete}
                disabled={finishDisabled}
                className="flex items-center gap-1.5 px-4 py-1.5 text-xs font-semibold rounded-lg bg-zinc-900 text-white dark:bg-zinc-100 dark:text-zinc-900 hover:opacity-90 transition-opacity cursor-pointer shadow-sm disabled:cursor-not-allowed disabled:opacity-50"
              >
                <span>{finishLabel}</span>
              </button>
            )}
          </div>
        )}
      </div>
    );
  }

  /* ─────────────────────────────────────────────────────────────
     Modalidad 2: HORIZONTAL CLÁSICO (Barra superior y panel único)
     ───────────────────────────────────────────────────────────── */
  return (
    <div className={cn('flex flex-col gap-4 w-full p-5 rounded-xl border border-soft bg-white  shadow-sm', className)}>
      <div className="flex items-center justify-between border-b border-soft pb-4">
        <div className="flex-1 min-w-0 pr-4">
          <Stepper
            steps={resolvedSteps}
            activeStep={currentStep}
            orientation="horizontal"
            onStepClick={handleStepClick}
          />
        </div>
        <Pill size="xs" variant="default" className="shrink-0">Paso {currentStep + 1} de {resolvedSteps.length}</Pill>
      </div>

      <div className="py-2 min-h-[140px]">
        {activeStepItem?.content}
      </div>

      <div className="flex items-center justify-between pt-4 border-t border-soft">
        <button
          type="button"
          disabled={isFirst}
          onClick={handlePrev}
          className="flex items-center gap-1.5 px-3 py-1.5 text-xs font-semibold rounded-lg border border-soft hover:bg-[var(--background-muted)] disabled:opacity-40 disabled:cursor-not-allowed transition-colors cursor-pointer"
        >
          <ArrowLeft className="size-3.5" />
          Anterior
        </button>

        <div className="flex items-center gap-2">
          {extraActions}
          {(!isLast || showFinish) && <button
            type="button"
            onClick={handleNext}
            disabled={isLast && finishDisabled}
            className="flex items-center gap-1.5 px-3.5 py-1.5 text-xs font-semibold rounded-lg bg-zinc-900 text-white dark:bg-zinc-100 dark:text-zinc-900 hover:opacity-90 transition-opacity cursor-pointer shadow-sm disabled:cursor-not-allowed disabled:opacity-50"
          >
            <span>{isLast ? finishLabel : 'Siguiente'}</span>
            {!isLast && <ArrowRight className="size-3.5" />}
          </button>}
        </div>
      </div>
    </div>
  );
});
