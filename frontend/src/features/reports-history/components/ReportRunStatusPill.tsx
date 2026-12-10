import { Pill } from '@/shared/ui/Pill/Pill';
import { statusTone, translateStatus } from '../domain/reportRunPresentation';

const glowColor: Record<ReturnType<typeof statusTone>, string> = {
  yes: 'emerald',
  neutral: 'amber',
  no: 'rose',
};

export function ReportRunStatusPill({ status }: { status: string }) {
  const tone = statusTone(status);
  return (
    <Pill className="max-w-full" showIcon glowColor={glowColor[tone]}>
      <span className="truncate text-xs text-secondary-color">{translateStatus(status)}</span>
    </Pill>
  );
}
