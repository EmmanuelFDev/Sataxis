import React, { useLayoutEffect, useRef, useState } from 'react';
import { ExpandableTextToggle } from '@/shared/ui/ExpandableTextToggle/ExpandableTextToggle';

export interface ExpandableResultCellProps {
  lines: string[];
}

export const ExpandableResultCell: React.FC<ExpandableResultCellProps> = ({
  lines,
}) => {
  const [isExpanded, setIsExpanded] = useState(false);
  const [hasVisualOverflow, setHasVisualOverflow] = useState(false);
  const collapsedTextRef = useRef<HTMLSpanElement>(null);

  const safeLines = lines ?? [];
  const singleLineCombined = safeLines.join(' · ').replace(/\s+/g, ' ').trim();

  useLayoutEffect(() => {
    if (isExpanded) return;

    const element = collapsedTextRef.current;
    if (!element) return;

    const updateOverflow = () => {
      setHasVisualOverflow(element.scrollWidth > element.clientWidth + 1);
    };

    updateOverflow();
    if (typeof ResizeObserver === 'undefined') return;

    const observer = new ResizeObserver(updateOverflow);
    observer.observe(element);
    return () => observer.disconnect();
  }, [isExpanded, singleLineCombined]);

  if (safeLines.length === 0) {
    return <span className="text-secondary-color">-</span>;
  }

  if (isExpanded) {
    return (
      <div className="flex w-full min-w-0 self-start flex-col py-1.5 text-xs font-normal leading-relaxed text-primary-color whitespace-normal break-words overflow-visible select-text">
        <div className="space-y-1 whitespace-normal break-words">
          {safeLines.map((line, idx) => (
            <p key={idx} className="whitespace-normal break-words leading-relaxed text-primary-color">
              {line}
            </p>
          ))}
        </div>
        <ExpandableTextToggle
          expanded
          onToggle={() => setIsExpanded(false)}
          className="mt-1.5 w-fit cursor-pointer leading-relaxed"
        />
      </div>
    );
  }

  return (
    <div
      className="flex h-full w-full min-w-0 items-center gap-1 text-xs font-normal leading-normal text-primary-color select-text"
      title={safeLines.join('\n')}
    >
      <span ref={collapsedTextRef} className="block min-w-0 flex-1 truncate leading-normal">
        {singleLineCombined}
      </span>
      {hasVisualOverflow && (
        <ExpandableTextToggle
          expanded={false}
          onToggle={() => setIsExpanded(true)}
          className="inline-flex shrink-0 cursor-pointer items-center self-center leading-none"
        />
      )}
    </div>
  );
};

export default ExpandableResultCell;
