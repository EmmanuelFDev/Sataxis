import type { ReactNode } from 'react';
import { UiTooltip } from '@/components/tooltip/tooltip';

interface OverflowItemListTooltipProps {
  items: readonly string[];
  title?: string;
  children: ReactNode;
}

export function OverflowItemListContent({ items, title }: { items: readonly string[]; title?: string }) {
  return <div className="w-72 max-w-[calc(100vw-2rem)] p-2">
    {title && <p className="m-0 px-1 pb-1.5 text-xs font-semibold text-primary-color">{title}</p>}
    <div className="max-h-48 overflow-y-auto sataxis-custom-scrollbar">
      {items.map((item, index) => <div
        key={`${item}-${index}`}
        className="border-b border-soft px-1 py-1.5 text-xs font-normal text-primary-color last:border-b-0"
      >
        {item}
      </div>)}
    </div>
  </div>;
}

export function OverflowItemListTooltip({ items, title, children }: OverflowItemListTooltipProps) {
  return <UiTooltip
    text={<OverflowItemListContent items={items} title={title} />}
    interactive
    closeOnScroll={false}
    delay={150}
    side="top"
    align="start"
    triggerElement="span"
    triggerClassName="inline-flex min-w-0"
  >
    {children}
  </UiTooltip>;
}

export function CompactItemSummary({
  items,
  visibleCount = 2,
  tooltipTitle,
  withTooltip = true,
}: {
  items: readonly string[];
  visibleCount?: number;
  tooltipTitle?: string;
  withTooltip?: boolean;
}) {
  const visible = items.slice(0, visibleCount);
  const hiddenCount = Math.max(0, items.length - visible.length);
  if (hiddenCount === 0) return <>{visible.join(', ')}</>;

  const overflowLabel = <span
    tabIndex={withTooltip ? 0 : undefined}
    className="cursor-help rounded-sm underline decoration-dotted underline-offset-2 outline-none focus-visible:ring-2 focus-visible:ring-[var(--input-focus-border)]"
  >
    {hiddenCount} más
  </span>;

  return <>{visible.join(', ')} y{' '}{withTooltip
    ? <OverflowItemListTooltip items={items} title={tooltipTitle}>{overflowLabel}</OverflowItemListTooltip>
    : overflowLabel}</>;
}
