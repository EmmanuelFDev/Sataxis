import { Check } from 'lucide-react';
import { cn } from '@/lib/utils';

interface LogicalAccountProgressiveStepperProps {
  step1Label: string;
  onBackToStep1: () => void;
  disabled?: boolean;
}

export function LogicalAccountProgressiveStepper({
  step1Label,
  onBackToStep1,
  disabled = false,
}: LogicalAccountProgressiveStepperProps) {
  return (
    <nav aria-label="Progreso de la operación" className="mt-2.5 flex items-center gap-2 border-t border-soft pt-2.5">
      <button
        type="button"
        disabled={disabled}
        onClick={onBackToStep1}
        className={cn(
          'flex shrink-0 items-center gap-1.5 text-xs font-medium text-secondary-color transition-colors hover:text-primary-color',
          disabled && 'cursor-not-allowed opacity-50',
        )}
      >
        <span className="inline-flex size-5 items-center justify-center rounded-full bg-slate-900 text-white">
          <Check size={12} strokeWidth={2.5} aria-hidden="true" />
        </span>
        <span>{step1Label}</span>
      </button>

      <div className="h-[1.5px] flex-1 bg-slate-900" aria-hidden="true" />

      <div className="flex shrink-0 items-center gap-1.5 text-xs font-semibold text-primary-color" aria-current="step">
        <span className="inline-flex size-5 items-center justify-center rounded-full bg-slate-900 text-xs font-semibold text-white">
          2
        </span>
        <span>Cuentas</span>
      </div>

      <div className="h-[1.5px] flex-1 bg-slate-200" aria-hidden="true" />

      <div className="flex shrink-0 items-center gap-1.5 text-xs text-secondary-color">
        <span className="inline-flex size-5 items-center justify-center rounded-full border border-slate-300 text-xs font-medium text-secondary-color">
          3
        </span>
        <span>Confirmar</span>
      </div>
    </nav>
  );
}
