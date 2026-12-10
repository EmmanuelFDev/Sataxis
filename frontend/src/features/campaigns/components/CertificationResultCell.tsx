import { cn } from '@/lib/utils';

export interface CertificationResultCellProps {
  title: string;
  detail?: string | null;
  className?: string;
}

export function CertificationResultCell({ title, detail, className }: CertificationResultCellProps) {
  const primary = title.trim() || 'Sin resultado';
  const secondary = detail?.trim();

  return (
    <div className={cn('flex min-w-0 w-full flex-col gap-0.5 py-1.5 leading-5', className)}>
      <strong
        className="line-clamp-2 whitespace-normal break-words text-xs font-semibold text-primary-color"
        title={primary}
      >
        {primary}
      </strong>
      {secondary && (
        <span
          className="line-clamp-2 whitespace-pre-wrap break-words text-xs font-normal text-secondary-color"
          title={secondary}
        >
          {secondary}
        </span>
      )}
    </div>
  );
}
