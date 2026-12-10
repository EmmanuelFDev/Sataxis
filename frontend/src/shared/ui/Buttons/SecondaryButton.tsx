import Button from "@/components/ui/AxisButton/Button";
import type { ReactNode } from "react";

export interface SecondaryButtonProps {
  onClick?: () => void;
  children?: ReactNode;
  label?: string;
  size?: "xs" | "sm" | "md" | "lg" | "default";
  disabled?: boolean;
  loading?: boolean;
  className?: string;
  type?: "button" | "submit" | "reset";
}

export function SecondaryButton({
  onClick,
  children,
  label = "Cancelar",
  size = "sm",
  disabled = false,
  loading = false,
  className,
  type = "button",
}: SecondaryButtonProps) {
  return (
    <Button
      type={type}
      size={size}
      variant="secondary"
      disabled={disabled}
      loading={loading}
      className={className}
      onClick={onClick}
    >
      {children ?? label}
    </Button>
  );
}

export default SecondaryButton;
