import { useEffect, useState } from 'react';

export const CERTIFICATION_PROGRESS_BREAKPOINTS = [0, 16, 24, 48, 66, 94, 100] as const;

const PSYCHOLOGICAL_PROGRESS_STEP_MS = 1_200;

interface PsychologicalProgressOptions {
  progressKey: string;
  authoritativePercent: number;
  isActive: boolean;
  isTerminal: boolean;
}

interface PsychologicalProgressState {
  progressKey: string;
  percent: number;
}

function clampPercent(value: number): number {
  if (!Number.isFinite(value)) return 0;
  return Math.max(0, Math.min(100, Math.round(value)));
}

function visualCeiling(authoritativePercent: number): number {
  const nextBreakpoint = CERTIFICATION_PROGRESS_BREAKPOINTS.find(
    breakpoint => breakpoint > authoritativePercent,
  );
  return nextBreakpoint === undefined
    ? 100
    : Math.max(authoritativePercent, nextBreakpoint - 1);
}

function prefersReducedMotion(): boolean {
  return typeof window !== 'undefined'
    && typeof window.matchMedia === 'function'
    && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
}

/**
 * Suaviza exclusivamente la presentación entre hitos autoritativos del backend.
 * Nunca cruza el próximo hito ni altera el progreso almacenado o recibido por SignalR.
 */
export function usePsychologicalProgress({
  progressKey,
  authoritativePercent,
  isActive,
  isTerminal,
}: PsychologicalProgressOptions): number {
  const normalizedPercent = clampPercent(authoritativePercent);
  const [state, setState] = useState<PsychologicalProgressState>({
    progressKey,
    percent: normalizedPercent,
  });

  useEffect(() => {
    setState(current => {
      if (current.progressKey !== progressKey) {
        return { progressKey, percent: normalizedPercent };
      }
      if (!isActive || isTerminal || prefersReducedMotion()) {
        return current.percent === normalizedPercent
          ? current
          : { progressKey, percent: normalizedPercent };
      }

      const synchronizedPercent = Math.max(current.percent, normalizedPercent);
      return synchronizedPercent === current.percent
        ? current
        : { progressKey, percent: synchronizedPercent };
    });
  }, [isActive, isTerminal, normalizedPercent, progressKey]);

  useEffect(() => {
    if (!isActive || isTerminal || normalizedPercent >= 100 || prefersReducedMotion()) {
      return undefined;
    }

    const ceiling = visualCeiling(normalizedPercent);
    const timer = window.setInterval(() => {
      setState(current => {
        if (current.progressKey !== progressKey) return current;
        const synchronizedPercent = Math.max(current.percent, normalizedPercent);
        const nextPercent = Math.min(ceiling, synchronizedPercent + 1);
        return nextPercent === current.percent
          ? current
          : { progressKey, percent: nextPercent };
      });
    }, PSYCHOLOGICAL_PROGRESS_STEP_MS);

    return () => window.clearInterval(timer);
  }, [isActive, isTerminal, normalizedPercent, progressKey]);

  return state.progressKey === progressKey ? state.percent : normalizedPercent;
}
