import { useId, type InputHTMLAttributes, type ReactNode } from 'react';
import { MoreHorizontal } from 'lucide-react';
import Button from '@/components/ui/AxisButton/Button';
import { Input } from '@/components/ui/input';
import { Label } from '@/components/ui/label';
import { Pill } from '@/shared/ui/Pill/Pill';
import { Switch } from '@/shared/ui/Switch';
import { cn } from '@/lib/utils';

export function SettingsGrid({ children, className }: { children: ReactNode; className?: string }) {
  return <div className={cn('settingsGrid', className)}>{children}</div>;
}

export function SettingsColumns({ children, className }: { children: ReactNode; className?: string }) {
  return <div className={cn('settingsColumns', className)}>{children}</div>;
}

export function SettingsColumn({ children, className }: { children: ReactNode; className?: string }) {
  return <div className={cn('settingsColumn', className)}>{children}</div>;
}

export function SettingsPanel({
  id,
  title,
  description,
  actions,
  children,
  className,
  surface = true,
}: {
  id?: string;
  title?: ReactNode;
  description?: ReactNode;
  actions?: ReactNode;
  children?: ReactNode;
  className?: string;
  surface?: boolean;
}) {
  return (
    <section id={id} className={cn('settingsPanelSection', className)} aria-description={typeof description === 'string' ? description : undefined}>
      {(title || description || actions) && (
        <div className="settingsPanelHeader flex items-center justify-between gap-4">
          <div className="min-w-0">
            {title && <h3 className="text-sm font-semibold leading-5 text-primary-color">{title}</h3>}
            {description && <span className="sr-only">{description}</span>}
          </div>
          {actions && <div className="shrink-0">{actions}</div>}
        </div>
      )}
      {children && surface && (
        <div className="settingsPanel">
          <div className="settingsPanelBody">{children}</div>
        </div>
      )}
      {children && !surface && <div className="settingsPanelBody">{children}</div>}
    </section>
  );
}

export function SettingsActionRow({
  title,
  description,
  action,
}: {
  title: ReactNode;
  description?: ReactNode;
  action: ReactNode;
}) {
  return (
    <div className="settingsActionRow">
      <div className="min-w-0 pr-4">
        <h4 className="text-sm font-medium text-primary-color">{title}</h4>
        {description && <p className="mt-1 text-xs leading-5 text-subtitle-color">{description}</p>}
      </div>
      <div className="shrink-0">{action}</div>
    </div>
  );
}

export function SettingsMutedButton({
  children,
  disabled = false,
  onClick,
}: {
  children: ReactNode;
  disabled?: boolean;
  onClick: () => void;
}) {
  return (
    <Button
      type="button"
      variant="muted"
      size="sm"
      className="hover:bg-gray-200/80 !border-soft !text-primary-color"
      disabled={disabled}
      onClick={onClick}
    >
      {children}
    </Button>
  );
}

export function SettingsPropertyList({ children }: { children: ReactNode }) {
  return <dl className="settingsPropertyList">{children}</dl>;
}

export function SettingsPropertyRow({
  label,
  value,
  description,
}: {
  label: ReactNode;
  value: ReactNode;
  description?: ReactNode;
}) {
  return (
    <div className="settingsPropertyRow">
      <dt>
        <span className="text-sm font-medium text-secondary-color">{label}</span>
        {description && <span className="mt-1 block text-xs leading-5 text-subtitle-color">{description}</span>}
      </dt>
      <dd className="min-w-0 break-words text-sm font-normal text-primary-color">{value}</dd>
    </div>
  );
}

export function SettingsOverflowButton({
  label,
  onClick,
  disabled = false,
}: {
  label: string;
  onClick: () => void;
  disabled?: boolean;
}) {
  return (
    <Button
      type="button"
      variant="ghost"
      size="icon"
      focusRing={false}
      className="size-8 rounded-lg p-0"
      aria-label={label}
      disabled={disabled}
      onClick={onClick}
    >
      <MoreHorizontal size={17} aria-hidden="true" />
    </Button>
  );
}

export function SettingsField({
  label,
  htmlFor,
  description,
  children,
  wide = false,
  badge,
  required = false,
  error,
  layout = 'row',
}: {
  label: string;
  htmlFor?: string;
  description?: string;
  children: ReactNode;
  wide?: boolean;
  badge?: string;
  required?: boolean;
  error?: ReactNode;
  layout?: 'row' | 'stacked';
}) {
  const generatedId = useId();
  const descriptionId = `${generatedId.replace(/:/g, '')}-description`;
  return (
    <div className={cn('settingsFieldRow', layout === 'stacked' && 'settingsFieldRowStacked', wide && 'sm:col-span-2')}>
      <div className="settingsFieldCopy min-w-0">
        <Label htmlFor={htmlFor} className="m-0 flex w-full items-center justify-between gap-2 text-sm font-medium text-primary-color">
          <span>{label}{required && <span className="ml-1 font-bold text-orange-500">*</span>}</span>
          {badge && <Pill variant="slate" size="xs">{badge}</Pill>}
        </Label>
        {description && !error && <p id={descriptionId} className="mt-1 text-xs leading-5 text-subtitle-color">{description}</p>}
        {error && <p id={descriptionId} className="mt-1 text-xs font-medium leading-5 text-destructive">{error}</p>}
      </div>
      <div className="settingsFieldControl min-w-0">{children}</div>
    </div>
  );
}

export function SettingsSwitch({
  checked,
  onChange,
  disabled,
  label,
  description,
  ariaLabel,
}: {
  checked: boolean;
  onChange: (value: boolean) => void;
  disabled?: boolean;
  label?: string;
  description?: string;
  ariaLabel?: string;
}) {
  const generatedId = useId();
  const switchId = `setting-switch-${generatedId.replace(/:/g, '')}`;

  if (!label && !description) {
    return (
      <Switch
        checked={checked}
        onCheckedChange={onChange}
        disabled={disabled}
        aria-label={ariaLabel ?? 'Cambiar estado'}
      />
    );
  }

  return (
    <div className="settingsSwitchRow flex w-full min-w-0 items-center justify-between gap-4">
      <div className="min-w-0 flex-1 pr-4">
        {label && (
          <label htmlFor={switchId} className="block cursor-pointer text-sm font-medium text-primary-color">
            {label}
          </label>
        )}
        {description && (
          <p id={`${switchId}-description`} className="mt-1 max-w-3xl text-xs leading-5 text-subtitle-color">
            {description}
          </p>
        )}
      </div>
      <Switch
        id={switchId}
        checked={checked}
        onCheckedChange={onChange}
        disabled={disabled}
        aria-describedby={description ? `${switchId}-description` : undefined}
      />
    </div>
  );
}

export function SettingsStatusPill({
  tone,
  children,
}: {
  tone: 'success' | 'warning' | 'neutral' | 'danger' | 'info';
  children: ReactNode;
}) {
  return (
    <Pill variant="slate" glowColor={tone} showIcon size="sm">
      {children}
    </Pill>
  );
}

export function SettingsNumberInput({
  unit,
  className,
  ...props
}: InputHTMLAttributes<HTMLInputElement> & { unit?: string }) {
  return (
    <div className="relative min-w-0">
      <Input type="number" className={cn(unit && '!pr-20', className)} {...props} />
      {unit && (
        <span className="pointer-events-none absolute inset-y-0 right-3 flex items-center text-xs font-medium text-secondary-color">
          {unit}
        </span>
      )}
    </div>
  );
}
