import { useEffect, useRef, type HTMLAttributes } from 'react';

export interface AnimatedNumberProps extends Omit<HTMLAttributes<HTMLSpanElement>, 'children'> {
  value: number;
  duration?: number;
  initialValue?: number;
  animateDecreases?: boolean;
  format?: (value: number) => string;
}

const defaultFormat = (value: number) => String(value);

/** Conteo visual sin renders por frame, con aceleración exponencial y respeto por movimiento reducido. */
export function AnimatedNumber({
  value,
  duration = 1900,
  initialValue = 0,
  animateDecreases = true,
  format = defaultFormat,
  ...props
}: AnimatedNumberProps) {
  const elementRef = useRef<HTMLSpanElement>(null);
  const currentValueRef = useRef(initialValue);
  const formatRef = useRef(format);
  formatRef.current = format;

  useEffect(() => {
    const element = elementRef.current;
    if (!element) return;
    const from = currentValueRef.current;
    const reduceMotion = typeof window.matchMedia === 'function'
      && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    if (value === from || reduceMotion || duration <= 0 || (!animateDecreases && value < from)) {
      currentValueRef.current = value;
      element.textContent = formatRef.current(value);
      return;
    }

    let animationFrame = 0;
    let startedAt: number | null = null;
    const update = (timestamp: number) => {
      startedAt ??= timestamp;
      const progress = Math.min((timestamp - startedAt) / duration, 1);
      const easedProgress = progress === 0 ? 0 : 2 ** (10 * progress - 10);
      const displayedValue = progress === 1 ? value : Math.round(from + ((value - from) * easedProgress));
      currentValueRef.current = displayedValue;
      element.textContent = formatRef.current(displayedValue);
      if (progress < 1) animationFrame = window.requestAnimationFrame(update);
    };
    animationFrame = window.requestAnimationFrame(update);
    return () => window.cancelAnimationFrame(animationFrame);
  }, [animateDecreases, duration, value]);

  return <span ref={elementRef} data-animated-number {...props}>{format(initialValue)}</span>;
}

export default AnimatedNumber;
