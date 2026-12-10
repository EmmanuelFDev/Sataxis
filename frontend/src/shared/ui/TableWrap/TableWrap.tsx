import type { HTMLAttributes, ReactNode } from "react";
import "./TableWrap.css";

export interface TableWrapProps extends HTMLAttributes<HTMLDivElement> {
  children: ReactNode;
  className?: string;
}

export function TableWrap({ children, className = "", ...props }: TableWrapProps) {
  return (
    <div className={`TableWrap ${className}`.trim()} {...props}>
      {children}
    </div>
  );
}
