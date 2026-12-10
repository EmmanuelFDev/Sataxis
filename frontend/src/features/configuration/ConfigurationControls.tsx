import type { ReactNode } from "react";
import Button from "@/components/ui/AxisButton/Button";

export function PremiumToggle({
  checked,
  onChange,
  disabled = false,
  label,
  description,
}: {
  checked: boolean;
  onChange: (value: boolean) => void;
  disabled?: boolean;
  label?: string;
  description?: string;
}) {
  return (
    <div className="premiumToggleControl">
      {(label || description) && (
        <div className="premiumToggleCopy">
          {label && <strong>{label}</strong>}
          {description && <span>{description}</span>}
        </div>
      )}
      <button
        type="button"
        role="switch"
        aria-checked={checked}
        aria-label={label ?? (checked ? "Desactivar" : "Activar")}
        className={`premiumToggle ${checked ? "isOn" : "isOff"}`}
        disabled={disabled}
        onClick={() => onChange(!checked)}
      >
        <span className="premiumToggleTrack" aria-hidden="true">
          <span className="premiumToggleThumb" />
        </span>
        <span className="premiumToggleState">
          {checked ? "Activado" : "Desactivado"}
        </span>
      </button>
    </div>
  );
}

export function ConfigField({
  label,
  description,
  children,
  wide = false,
  badge,
}: {
  label: string;
  description?: string;
  children: ReactNode;
  wide?: boolean;
  badge?: string;
}) {
  return (
    <label className={`premiumConfigField ${wide ? "wide" : ""}`}>
      <span className="premiumConfigFieldHeader">
        <span>{label}</span>
        {badge && <em>{badge}</em>}
      </span>
      {children}
      {description && <small>{description}</small>}
    </label>
  );
}

export function SectionHeader({
  eyebrow,
  title,
  description,
  actions,
}: {
  eyebrow: string;
  title: string;
  description: string;
  actions?: ReactNode;
}) {
  return (
    <div className="premiumSectionHeader">
      <div>
        <span className="text-secondary-color">{eyebrow}</span>
        <h2>{title}</h2>
        <p className="text-secondary-color">{description}</p>
      </div>
      {actions && <div className="text-secondary-color">{actions}</div>}
    </div>
  );
}

export function StatusPill({
  tone,
  children,
}: {
  tone: "success" | "warning" | "neutral" | "danger" | "info";
  children: ReactNode;
}) {
  return <span className={`premiumStatusPill ${tone}`}>{children}</span>;
}

export function ConfirmDialog({
  open,
  title,
  description,
  confirmLabel,
  cancelLabel = "Cancelar",
  tone = "primary",
  busy = false,
  confirmDisabled = false,
  children,
  onConfirm,
  onCancel,
}: {
  open: boolean;
  title: string;
  description: string;
  confirmLabel: string;
  cancelLabel?: string;
  tone?: "primary" | "danger";
  busy?: boolean;
  confirmDisabled?: boolean;
  children?: ReactNode;
  onConfirm: () => void;
  onCancel: () => void;
}) {
  if (!open) return null;
  return (
    <div className="premiumDialogBackdrop" role="presentation" onMouseDown={onCancel}>
      <section
        className="premiumDialog"
        role="dialog"
        aria-modal="true"
        aria-labelledby="premium-dialog-title"
        onMouseDown={(event) => event.stopPropagation()}
      >
        <div className="premiumDialogIcon" aria-hidden="true">!</div>
        <div>
          <h3 id="premium-dialog-title">{title}</h3>
          <p>{description}</p>
        </div>
        {children && <div className="premiumDialogBody">{children}</div>}
        <div className="premiumDialogActions">
          <Button type="button" variant="ghost" onClick={onCancel} disabled={busy}>
            {cancelLabel}
          </Button>
          <Button
            type="button"
            variant={tone === "danger" ? "error" : "primary"}
            onClick={onConfirm}
            disabled={busy || confirmDisabled}
            loading={busy}
          >
            {confirmLabel}
          </Button>
        </div>
      </section>
    </div>
  );
}
