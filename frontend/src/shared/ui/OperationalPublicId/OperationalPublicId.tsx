import type { FC } from 'react';
import { CopyButton } from '@/shared/ui/Buttons/CopyButton';
import { cn } from '@/lib/utils';

export interface OperationalPublicIdProps {
  id: string;
  shortLength?: number;
  label?: string;
  className?: string;
}

export const OperationalPublicId: FC<OperationalPublicIdProps> = ({
  id,
  shortLength,
  label = 'ID público',
  className,
}) => {
  const publicId = String(id || '').trim();
  const shortId = shortLength
    ? publicId.slice(0, shortLength)
    : publicId.split('-')[0] || publicId;

  return (
    <div className={cn('flex min-w-0 items-center gap-1.5 whitespace-nowrap', className)}>
      <span
        className="select-text font-mono text-[10px] font-normal text-secondary-color"
        title={`${label}: ${publicId}`}
      >
        {shortId}
      </span>
      <CopyButton
        text={publicId}
        label={`Copiar ${label.toLowerCase()}`}
        copiedLabel="Copiado"
        showText={false}
        tooltipText={`Copiar ${label.toLowerCase()}`}
        size="xs"
        className="!border-0 !bg-transparent !p-0.5"
      />
    </div>
  );
};

export default OperationalPublicId;
