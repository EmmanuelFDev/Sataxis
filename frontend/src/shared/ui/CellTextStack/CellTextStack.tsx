import type { ReactNode } from "react";

export interface CellTextStackProps {
  primary?: ReactNode;
  secondary?: ReactNode;
  className?: string;
  primaryClassName?: string;
  secondaryClassName?: string;
  wrap?: boolean;
}

export function CellTextStack({
  primary,
  secondary,
  className = "",
  primaryClassName = "font-bold text-primary-color text-sm",
  secondaryClassName = "text-xs font-normal text-secondary-color",
  wrap = false,
}: CellTextStackProps) {
  const rootOverflow = wrap ? 'h-auto justify-start overflow-visible leading-normal' : 'h-full justify-center overflow-hidden leading-tight';
  const textOverflow = wrap ? 'whitespace-pre-wrap break-words overflow-visible' : 'truncate';
  return (
    <div
      className={`flex min-w-0 w-full flex-col text-start ${rootOverflow} ${className}`.trim()}
      style={{ gap: "0.1rem" }}
    >
      <div className={`${textOverflow} ${primaryClassName}`} title={typeof primary === 'string' ? primary : undefined}>
        {primary}
      </div>
      {secondary != null && secondary !== "" && (
        <div className={`${textOverflow} ${secondaryClassName}`} title={typeof secondary === 'string' ? secondary : undefined}>
          {secondary}
        </div>
      )}
    </div>
  );
}
