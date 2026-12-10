import * as React from "react";
import * as SelectPrimitive from "@radix-ui/react-select";

export function InfiniteSelectPortal({ children }: { children: React.ReactNode }) {
  return <SelectPrimitive.Portal>{children}</SelectPrimitive.Portal>;
}

export default InfiniteSelectPortal;
