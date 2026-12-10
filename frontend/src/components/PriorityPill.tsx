import { getCanonicalStatus, getCanonicalPriority, responsibleStatusLabel, responsiblePriorityLabel } from '@/features/responsibles/domain/responsiblePresentation';
import { Pill } from '@/shared/ui/Pill/Pill';
import { IndicatorPill } from '@/shared/ui/IndicatorPill';
import { StatusIndicatorIcon } from '@/shared/ui/StatusIndicatorIcon';
import TooltipIconButton from './TooltipIconButton';

export const PriorityNoneIcon = () => (
  <svg width="16" height="16" viewBox="0 0 16 16" fill="none" xmlns="http://www.w3.org/2000/svg">
    <rect x="1" y="7" width="4" height="2" rx="1" fill="#D1D5DB" />
    <rect x="6" y="7" width="4" height="2" rx="1" fill="#D1D5DB" />
    <rect x="11" y="7" width="4" height="2" rx="1" fill="#D1D5DB" />
  </svg>
);

export const PriorityLowIcon = () => (
  <svg width="16" height="16" viewBox="0 0 16 16" fill="none" xmlns="http://www.w3.org/2000/svg">
    <rect x="1" y="8" width="3" height="6" rx="1" fill="#6B7280" />
    <rect x="6" y="5" width="3" height="9" rx="1" fill="#D1D5DB" />
    <rect x="11" y="2" width="3" height="12" rx="1" fill="#D1D5DB" />
  </svg>
);

export const PriorityMediumIcon = () => (
  <svg width="16" height="16" viewBox="0 0 16 16" fill="none" xmlns="http://www.w3.org/2000/svg">
    <rect x="1" y="8" width="3" height="6" rx="1" fill="#6B7280" />
    <rect x="6" y="5" width="3" height="9" rx="1" fill="#6B7280" />
    <rect x="11" y="2" width="3" height="12" rx="1" fill="#D1D5DB" />
  </svg>
);

export const PriorityHighIcon = ({ className = "text-[#6B7280]" }: { className?: string }) => (
  <svg width="16" height="16" viewBox="0 0 16 16" fill="none" xmlns="http://www.w3.org/2000/svg" className={className}>
    <rect x="1" y="8" width="3" height="6" rx="1" fill="currentColor" />
    <rect x="6" y="5" width="3" height="9" rx="1" fill="currentColor" />
    <rect x="11" y="2" width="3" height="12" rx="1" fill="currentColor" />
  </svg>
);

export const CorrectIcon = ({ className }: { className?: string }) => (
  <StatusIndicatorIcon tone="neutral" className={className} />
);




interface PriorityPillProps {
  value: string;
  minimal?: boolean;
  hideWhenActive?: boolean;
}
interface StatusIndicatorPillProps extends PriorityPillProps {
  icon?: React.ReactNode;
}
export function StatusIndicatorPill({
  value,
  minimal = false,
  hideWhenActive = false,
  icon,
}: StatusIndicatorPillProps) {
  const canonical = getCanonicalStatus(value);
  if (hideWhenActive && canonical === 'Active') return null;
  const text = responsibleStatusLabel(value);
  const resolvedIcon = icon ?? (canonical
    ? <StatusIndicatorIcon tone={canonical === 'Active' ? 'active' : 'inactive'} />
    : undefined);


  return (
    minimal ?
      <TooltipIconButton tooltipText={text}>
        <Pill>
          {resolvedIcon}
        </Pill>
      </TooltipIconButton>
      :
      <IndicatorPill
        label={text}
        icon={resolvedIcon}
      />
  );
}

function PriorityPill({
  value,
  minimal = true
}: PriorityPillProps) {
  const canonical = getCanonicalPriority(value);
  const text = responsiblePriorityLabel(value);
  const hasIcon = Boolean(canonical);

  return (
    minimal ?
      <TooltipIconButton tooltipText={text}>
        <Pill>
          {canonical === "None" && <PriorityNoneIcon />}
          {canonical === "Low" && <PriorityLowIcon />}
          {canonical === "Medium" && <PriorityMediumIcon />}
          {canonical === "High" && <PriorityHighIcon />}
          {canonical === "Critical" && <PriorityHighIcon />}
        </Pill>
      </TooltipIconButton>
      :
      <Pill className={hasIcon ? "!pl-2.5 !pr-3.5" : ""}>
        <div className="flex items-center justify-center gap-1.5 px-0">
          {hasIcon && (
            <div className="flex items-center justify-center shrink-0 gap-0.5">
              {canonical === "None" && <PriorityNoneIcon />}
              {canonical === "Low" && <PriorityLowIcon />}
              {canonical === "Medium" && <PriorityMediumIcon />}
              {canonical === "High" && <PriorityHighIcon />}
              {canonical === "Critical" && <PriorityHighIcon />}
            </div>
          )}
          <span className="text-secondary-color pr-0.5 truncate">
            {text}
          </span>
        </div>
      </Pill>
  );
}
export default PriorityPill;

export const BaseBadge = ({ children, className, hasShadow = true }: { children: React.ReactNode; className: string; hasShadow?: boolean }) => {

  return (
    <span className={`inline-flex  px-2 py-3 items-center min-w-[4rem] justify-center rounded-md py-0.5 text-xs font-medium w-fit whitespace-nowrap shrink-0 gap-1 focus-visible:border-ring focus-visible:ring-ring/50 focus-visible:ring-[3px] aria-invalid:ring-destructive/20  aria-invalid:border-destructive transition-[color,box-shadow] overflow-hidden px-1.5
       ${className}`}
      style={{
        maxHeight: '1.5rem',
        boxShadow: hasShadow ? ' inset 0px 3px 0px -1px rgba(255, 253, 253, 1),0px 1.4px 1.3px rgba(175, 177, 178, 0.14)' : ''
      }}
    >
      {children}
    </span>
  );
}
