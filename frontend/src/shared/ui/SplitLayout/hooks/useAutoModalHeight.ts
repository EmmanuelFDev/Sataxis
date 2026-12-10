import { useEffect, useLayoutEffect, useRef } from 'react';

interface UseAutoModalHeightOptions {
  enabled: boolean;
  transitionDurationMs?: number;
  easing?: string;
  animateWidth?: boolean;
  layoutKey?: string | number | boolean;
  restoredStyle?: {
    width?: string;
    minWidth?: string;
    maxWidth?: string;
    minHeight?: string;
  };
}

/**
 * Curva simétrica ease-in-out (Material Standard): arranque progresivo sin golpe inicial
 * y aterrizaje suave al final para que expandir y contraer se sientan igual de fluidos.
 */
const MODAL_HEIGHT_EASING = 'cubic-bezier(0.4, 0, 0.2, 1)';

function prefersReducedMotion(): boolean {
  return (
    typeof window !== 'undefined' &&
    typeof window.matchMedia === 'function' &&
    window.matchMedia('(prefers-reduced-motion: reduce)').matches
  );
}

export function useAutoModalHeight({
  enabled,
  transitionDurationMs = 300,
  easing = MODAL_HEIGHT_EASING,
  animateWidth = false,
  layoutKey,
  restoredStyle,
}: UseAutoModalHeightOptions) {
  const cardRef = useRef<HTMLDivElement>(null);
  const headerRef = useRef<HTMLDivElement>(null);
  const contentMeasureRef = useRef<HTMLDivElement>(null);
  const prevHeightRef = useRef<number>(0);
  const targetHeightRef = useRef<number>(0);
  const prevWidthRef = useRef<number>(0);
  const targetWidthRef = useRef<number>(0);
  const timerRef = useRef<number>(0);
  const isAnimatingRef = useRef<boolean>(false);
  const needsRecheckRef = useRef<boolean>(false);
  const triggerRef = useRef<(() => void) | null>(null);
  const restoredStyleRef = useRef(restoredStyle);
  restoredStyleRef.current = restoredStyle;

  useEffect(() => {
    if (!enabled) return;

    const cardEl = cardRef.current;
    if (!cardEl) return;

    const measure = (el: HTMLElement) => {
      const rect = el.getBoundingClientRect();
      return { width: rect.width, height: rect.height };
    };

    const restoreIdleStyles = (card: HTMLDivElement) => {
      const target = restoredStyleRef.current;
      card.style.transition = '';
      card.style.willChange = '';
      card.style.height = '';
      if (target) {
        card.style.minHeight = target.minHeight ?? '';
      }
      if (animateWidth) {
        card.style.width = target?.width ?? '';
        card.style.minWidth = target?.minWidth ?? '';
        card.style.maxWidth = target?.maxWidth ?? '';
      }
    };

    const initial = measure(cardEl);
    prevHeightRef.current = initial.height;
    targetHeightRef.current = initial.height;
    prevWidthRef.current = initial.width;
    targetWidthRef.current = initial.width;

    const startTransition = (
      card: HTMLDivElement,
      fromHeight: number,
      toHeight: number,
      fromWidth: number,
      toWidth: number,
    ) => {
      const shouldAnimHeight = Math.abs(toHeight - fromHeight) >= 2;
      const shouldAnimWidth = animateWidth && Math.abs(toWidth - fromWidth) >= 2;
      if (!shouldAnimHeight && !shouldAnimWidth) {
        restoreIdleStyles(card);
        prevHeightRef.current = toHeight;
        targetHeightRef.current = toHeight;
        prevWidthRef.current = toWidth;
        targetWidthRef.current = toWidth;
        return;
      }

      isAnimatingRef.current = true;
      needsRecheckRef.current = false;
      targetHeightRef.current = toHeight;
      targetWidthRef.current = toWidth;
      card.dataset.animating = 'true';

      const props: string[] = [];
      if (shouldAnimHeight) props.push('height');
      if (shouldAnimWidth) props.push('width');
      card.style.willChange = props.join(', ');

      // Fijar dimensiones iniciales exactas sin transición y forzar reflow antes de animar
      card.style.transition = 'none';
      if (shouldAnimHeight) {
        if (restoredStyleRef.current) {
          card.style.minHeight = '0px';
        }
        card.style.height = `${fromHeight}px`;
      }
      if (shouldAnimWidth) {
        card.style.minWidth = '0px';
        card.style.maxWidth = 'none';
        card.style.width = `${fromWidth}px`;
      }
      void card.offsetHeight;

      card.style.transition = props
        .map((prop) => `${prop} ${transitionDurationMs}ms ${easing}`)
        .join(', ');
      if (shouldAnimHeight) card.style.height = `${toHeight}px`;
      if (shouldAnimWidth) card.style.width = `${toWidth}px`;

      window.clearTimeout(timerRef.current);
      timerRef.current = window.setTimeout(finishAnimation, transitionDurationMs + 80);
    };

    const finishAnimation = () => {
      window.clearTimeout(timerRef.current);
      const card = cardRef.current;
      isAnimatingRef.current = false;
      if (!card) return;

      const expectedHeight = targetHeightRef.current;
      const expectedWidth = targetWidthRef.current;
      delete card.dataset.animating;
      restoreIdleStyles(card);

      const settled = measure(card);
      prevHeightRef.current = settled.height;
      targetHeightRef.current = settled.height;
      prevWidthRef.current = settled.width;
      targetWidthRef.current = settled.width;

      const heightChanged = Math.abs(settled.height - expectedHeight) >= 2;
      const widthChanged = animateWidth && Math.abs(settled.width - expectedWidth) >= 2;
      if (needsRecheckRef.current && (heightChanged || widthChanged) && !prefersReducedMotion()) {
        needsRecheckRef.current = false;
        startTransition(card, expectedHeight, settled.height, expectedWidth, settled.width);
        return;
      }

      needsRecheckRef.current = false;
    };

    const handleTransitionEnd = (event: TransitionEvent) => {
      if (event.target !== cardEl) return;
      if (event.propertyName !== 'height' && (!animateWidth || event.propertyName !== 'width')) return;
      if (!isAnimatingRef.current) return;
      finishAnimation();
    };

    const onContentChange = () => {
      const card = cardRef.current;
      if (!card) return;

      if (prefersReducedMotion()) {
        if (isAnimatingRef.current) finishAnimation();
        else {
          const current = measure(card);
          prevHeightRef.current = current.height;
          prevWidthRef.current = current.width;
        }
        return;
      }

      if (isAnimatingRef.current) {
        needsRecheckRef.current = true;
        return;
      }

      const live = measure(card);
      const fromHeight = prevHeightRef.current || live.height;
      const fromWidth = prevWidthRef.current || live.width;

      card.style.transition = 'none';
      restoreIdleStyles(card);
      const target = measure(card);

      const heightChanged = Math.abs(target.height - fromHeight) >= 2;
      const widthChanged = animateWidth && Math.abs(target.width - fromWidth) >= 2;
      if (!heightChanged && !widthChanged) {
        prevHeightRef.current = target.height;
        targetHeightRef.current = target.height;
        prevWidthRef.current = target.width;
        targetWidthRef.current = target.width;
        return;
      }

      startTransition(card, fromHeight, target.height, fromWidth, target.width);
    };

    triggerRef.current = onContentChange;
    cardEl.addEventListener('transitionend', handleTransitionEnd);

    const mo = new MutationObserver(() => {
      onContentChange();
    });

    if (contentMeasureRef.current) {
      mo.observe(contentMeasureRef.current, {
        childList: true,
        subtree: true,
      });
    }

    let ro: ResizeObserver | null = null;
    if (typeof ResizeObserver !== 'undefined') {
      ro = new ResizeObserver(() => {
        if (isAnimatingRef.current || !cardRef.current) return;
        const current = measure(cardRef.current);
        prevHeightRef.current = current.height;
        targetHeightRef.current = current.height;
        prevWidthRef.current = current.width;
        targetWidthRef.current = current.width;
      });
      ro.observe(cardEl);
    }

    return () => {
      triggerRef.current = null;
      mo.disconnect();
      ro?.disconnect();
      cardEl.removeEventListener('transitionend', handleTransitionEnd);
      window.clearTimeout(timerRef.current);
      if (cardEl) {
        delete cardEl.dataset.animating;
        restoreIdleStyles(cardEl);
      }
      isAnimatingRef.current = false;
      needsRecheckRef.current = false;
      prevHeightRef.current = 0;
      targetHeightRef.current = 0;
      prevWidthRef.current = 0;
      targetWidthRef.current = 0;
    };
  }, [enabled, transitionDurationMs, easing, animateWidth]);

  // Disparar transición sincrónicamente antes del paint cuando cambia el paso / ancho del modal
  useLayoutEffect(() => {
    if (!enabled || layoutKey === undefined) return;
    triggerRef.current?.();
  }, [enabled, layoutKey]);

  return {
    cardRef,
    headerRef,
    contentMeasureRef,
  };
}
