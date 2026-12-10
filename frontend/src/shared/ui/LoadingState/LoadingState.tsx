import type { ReactNode } from "react";

export interface LoadingStateProps {
  title: ReactNode;
  description?: ReactNode;
  className?: string;
}

export function LoadingState({
  title,
  description,
  className = "",
}: LoadingStateProps) {
  const classes = ["tabLoadingState", className].filter(Boolean).join(" ");

  return (
    <div className={classes} role="status" aria-live="polite" aria-busy="true">
      <strong>{title}</strong>
      {description && <span>{description}</span>}
    </div>
  );
}
