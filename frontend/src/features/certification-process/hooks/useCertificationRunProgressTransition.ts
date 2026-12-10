import { useEffect, useRef, useState } from 'react';

const ACTIVE_PROGRESS_MIN_DURATION_MS = 500;
const ACTIVE_PROGRESS_MAX_DURATION_MS = 700;
const TERMINAL_PROGRESS_MIN_DURATION_MS = 320;
const TERMINAL_PROGRESS_MAX_DURATION_MS = 650;
const TERMINAL_PROGRESS_HOLD_MS = 220;

function clampPercent(value: number): number {
  if (!Number.isFinite(value)) return 0;
  return Math.max(0, Math.min(100, Math.round(value)));
}

function animationDuration(from: number, to: number, terminal: boolean): number {
  const distance = Math.abs(to - from);
  if (terminal) {
    return Math.min(
      TERMINAL_PROGRESS_MAX_DURATION_MS,
      Math.max(TERMINAL_PROGRESS_MIN_DURATION_MS, distance * 6),
    );
  }

  return Math.min(
    ACTIVE_PROGRESS_MAX_DURATION_MS,
    Math.max(ACTIVE_PROGRESS_MIN_DURATION_MS, distance * 8),
  );
}

function prefersReducedMotion(): boolean {
  return typeof window !== 'undefined'
    && typeof window.matchMedia === 'function'
    && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
}

interface CertificationRunProgressTransitionOptions {
  isActive: boolean;
  isTerminal: boolean;
  targetPercent: number;
  fullySynchronized: boolean;
  synchronizationFailed: boolean;
}

interface CertificationRunProgressTransition {
  displayedPercent: number;
  showProgress: boolean;
  revealTerminalContent: boolean;
  completing: boolean;
  completionAnimationDone: boolean;
}

export function useCertificationRunProgressTransition({
  isActive,
  isTerminal,
  targetPercent,
  fullySynchronized,
  synchronizationFailed,
}: CertificationRunProgressTransitionOptions): CertificationRunProgressTransition {
  const startsActive = isActive && !isTerminal;
  const observedActiveRef = useRef(startsActive);
  const displayedPercentRef = useRef(startsActive ? 0 : clampPercent(targetPercent));
  const [displayedPercent, setDisplayedPercent] = useState(displayedPercentRef.current);
  const [completionAnimationDone, setCompletionAnimationDone] = useState(!startsActive);

  useEffect(() => {
    let animationFrame = 0;
    let holdTimer = 0;

    if (isActive && !isTerminal) {
      observedActiveRef.current = true;
      setCompletionAnimationDone(false);
    }

    const completingObservedRun = isTerminal && observedActiveRef.current;
    if (completingObservedRun) {
      setCompletionAnimationDone(false);
    }

    if (isTerminal && !observedActiveRef.current) {
      const terminalPercent = clampPercent(targetPercent);
      displayedPercentRef.current = terminalPercent;
      setDisplayedPercent(terminalPercent);
      setCompletionAnimationDone(true);
      return undefined;
    }

    const from = displayedPercentRef.current;
    const to = completingObservedRun ? 100 : clampPercent(targetPercent);
    const duration = prefersReducedMotion() ? 0 : animationDuration(from, to, completingObservedRun);

    const complete = () => {
      displayedPercentRef.current = to;
      setDisplayedPercent(to);
      if (!completingObservedRun) return;
      holdTimer = window.setTimeout(() => setCompletionAnimationDone(true), TERMINAL_PROGRESS_HOLD_MS);
    };

    if (duration === 0 || from === to) {
      complete();
      return () => window.clearTimeout(holdTimer);
    }

    const startedAt = performance.now();
    const animate = (now: number) => {
      const elapsed = Math.max(0, now - startedAt);
      const ratio = Math.min(1, elapsed / duration);
      const nextPercent = clampPercent(from + ((to - from) * ratio));
      displayedPercentRef.current = nextPercent;
      setDisplayedPercent(nextPercent);

      if (ratio < 1) {
        animationFrame = window.requestAnimationFrame(animate);
      } else {
        complete();
      }
    };

    animationFrame = window.requestAnimationFrame(animate);
    return () => {
      window.cancelAnimationFrame(animationFrame);
      window.clearTimeout(holdTimer);
    };
  }, [isActive, isTerminal, targetPercent]);

  const terminalPresentationReady = completionAnimationDone
    && (fullySynchronized || synchronizationFailed);
  const revealTerminalContent = fullySynchronized
    && (!observedActiveRef.current || completionAnimationDone);

  return {
    displayedPercent,
    showProgress: observedActiveRef.current && !terminalPresentationReady,
    revealTerminalContent,
    completing: observedActiveRef.current && isTerminal && !completionAnimationDone,
    completionAnimationDone,
  };
}
