import Button from "@/components/ui/AxisButton/Button";
import { Loader } from "@/components/ui/Loaders/Loader";
import type { ReactNode } from "react";

export interface PrimaryButtonProps {
  onClick?: () => void;
  children?: ReactNode;
  label?: string;
  size?: "xs" | "sm" | "md" | "lg" | "default";
  disabled?: boolean;
  loading?: boolean;
  className?: string;
  type?: "button" | "submit" | "reset";
}

export function PrimaryButton({
  onClick,
  children,
  label = "Crear",
  size = "md",
  disabled = false,
  loading = false,
  className,
  type = "button",
}: PrimaryButtonProps) {
  return (
    <Button
      type={type}
      size={size}
      variant="primary"
      disabled={disabled}
      aria-busy={loading}
      className={className}
      onClick={onClick}
    >
      {loading && <Loader type="spinner" color="currentColor" size={16} isLoading />}
      {children ?? label}
    </Button>
  );
}

export default PrimaryButton;
