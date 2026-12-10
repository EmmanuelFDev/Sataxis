import { X } from 'lucide-react';
import { cn } from '@/lib/utils';
import Button from '@/components/ui/AxisButton/Button';

export interface HiddenByFiltersNoticeProps {
  hiddenCount: number;
  onClearFilters: () => void;
  entitySingular?: string;
  entityPlural?: string;
  className?: string;
}

export function HiddenByFiltersNotice({
  hiddenCount,
  onClearFilters,
  className,
}: HiddenByFiltersNoticeProps) {
  if (hiddenCount <= 0) return null;

  const entityText = hiddenCount === 1 ? 'item' : 'items';
  const verbText = hiddenCount === 1 ? 'oculto' : 'ocultos';

  return (
    <div
      className={cn(
        'shrink-0 flex items-center justify-center gap-4 px-3 py-2 text-sm transition-colors select-none pt-4',
        className
      )}
    >
      <span className="text-secondary-color">
        <strong className="font-semibold text-primary-color">{hiddenCount} {entityText}</strong> {verbText} por filtros
      </span>
      <Button
        variant='ghost'
        type="button"
        onClick={onClearFilters}
        className="inline-flex items-center gap-1 !rounded-2xl py-0  h-8 px-2 pl-3 not-squircle font-medium text-sm text-primary-color transition-colors cursor-pointer"
      >
        Limpiar filtros
        <X className="size-3.5 shrink-0 text-secondary-color hover:text-blue-600" />
      </Button>
    </div>
  );
}
