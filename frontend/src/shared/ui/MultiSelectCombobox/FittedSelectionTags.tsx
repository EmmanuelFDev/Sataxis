import { useLayoutEffect, useRef, useState, type ReactElement } from 'react';
import { Pill } from '@/shared/ui/Pill/Pill';

export function HiddenSelectionCount({ count }: { count: number }) {
  return <Pill variant="slate" size="xs" className="font-semibold text-[10px]">+{count} más</Pill>;
}

export function FittedSelectionTags({ tags }: { tags: ReactElement[] }) {
  const rowRef = useRef<HTMLDivElement>(null);
  const measurementsRef = useRef<HTMLDivElement>(null);
  const [visibleCount, setVisibleCount] = useState(4);

  useLayoutEffect(() => {
    const row = rowRef.current;
    const measurements = measurementsRef.current;
    if (!row || !measurements) return;

    const measure = () => {
      const available = row.getBoundingClientRect().width;
      if (available <= 0) return;
      const gap = Number.parseFloat(getComputedStyle(row).columnGap) || 0;
      const widths = Array.from(measurements.children, child => child.getBoundingClientRect().width);
      let tagsWidth = 0;
      let visible = 0;
      for (let count = 1; count <= tags.length; count++) {
        tagsWidth += widths[count - 1] + (count > 1 ? gap : 0);
        const hidden = tags.length - count;
        const counterWidth = hidden > 0 ? gap + widths[tags.length + hidden - 1] : 0;
        if (tagsWidth + counterWidth <= available) visible = count;
      }
      setVisibleCount(tags.length > 0 ? Math.max(1, visible) : 0);
    };

    measure();
    if (typeof ResizeObserver === 'undefined') return;
    const observer = new ResizeObserver(measure);
    observer.observe(row);
    observer.observe(measurements);
    return () => observer.disconnect();
  }, [tags]);

  const hidden = Math.max(0, tags.length - visibleCount);
  return (
    <div ref={rowRef} className="relative flex min-w-0 flex-1 items-center gap-1 overflow-hidden">
      {tags.slice(0, visibleCount)}
      {hidden > 0 && <HiddenSelectionCount count={hidden} />}
      <div ref={measurementsRef} aria-hidden="true" className="pointer-events-none invisible absolute top-0 left-0 flex w-max items-center gap-1">
        {tags}
        {tags.map((_, index) => <HiddenSelectionCount key={index + 1} count={index + 1} />)}
      </div>
    </div>
  );
}
