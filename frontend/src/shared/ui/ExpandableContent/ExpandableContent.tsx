import { useId, useLayoutEffect, useRef, useState, type ReactNode } from 'react';
import { ExpandableTextToggle } from '@/shared/ui/ExpandableTextToggle/ExpandableTextToggle';
import { cn } from '@/lib/utils';

/** Limita sólo la presentación. El contenido completo no se recorta ni se transforma. */
export function ExpandableContent({ children, maxLines = 6, resetKey, className, label = 'contenido' }: {
  children: ReactNode;
  maxLines?: number;
  resetKey?: string;
  className?: string;
  label?: string;
}) {
  const id = useId();
  const ref = useRef<HTMLDivElement>(null);
  const [expanded, setExpanded] = useState(false);
  const [overflow, setOverflow] = useState(false);
  useLayoutEffect(() => { setExpanded(false); }, [resetKey]);
  useLayoutEffect(() => {
    const element = ref.current;
    if (!element || expanded) return undefined;
    const measure = () => setOverflow(element.scrollHeight > element.clientHeight + 1);
    measure();
    if (typeof ResizeObserver === 'undefined') return undefined;
    const observer = new ResizeObserver(measure);
    observer.observe(element);
    return () => observer.disconnect();
  }, [children, expanded, maxLines, resetKey]);
  return <div className={cn('min-w-0 max-w-full', className)}>
    <div id={id} ref={ref} className="min-w-0 whitespace-pre-wrap [overflow-wrap:anywhere] leading-6"
      style={expanded ? undefined : { maxHeight: `${maxLines * 1.5}rem`, overflow: 'hidden' }}>
      {children}
    </div>
    {(overflow || expanded) && <ExpandableTextToggle expanded={expanded}
      controls={id} label={label} onToggle={() => setExpanded(value => !value)} className="mt-1 w-fit" />}
  </div>;
}

export function ExpandableText({ text, maxLines = 6, className, label }: {
  text: string; maxLines?: number; className?: string; label?: string;
}) {
  return <ExpandableContent maxLines={maxLines} resetKey={text} className={className} label={label}>{text}</ExpandableContent>;
}
