import * as React from "react";
import * as SelectPrimitive from "@radix-ui/react-select";
import { InfiniteSelectContext } from "./context";

export interface InfiniteSelectRootProps extends SelectPrimitive.SelectProps {
  searchTerm: string;
  setSearchTerm: (term: string) => void;
  isLoading?: boolean;
  isFetchingNextPage?: boolean;
  hasNextPage?: boolean;
  fetchNextPage?: () => void;
  selectedLabel?: string;
  children: React.ReactNode;
}

export function InfiniteSelectRoot({
  searchTerm,
  setSearchTerm,
  isLoading = false,
  isFetchingNextPage = false,
  hasNextPage = false,
  fetchNextPage = () => { },
  selectedLabel,
  value,
  onValueChange,
  children,
  ...props
}: InfiniteSelectRootProps) {
  return (
    <InfiniteSelectContext.Provider
      value={{
        searchTerm,
        setSearchTerm,
        isLoading,
        isFetchingNextPage,
        hasNextPage,
        fetchNextPage,
        selectedLabel,
        value: value || "",
      }}
    >
      <SelectPrimitive.Root value={value} onValueChange={onValueChange} {...props}>
        <div className=""> {children}</div>
      </SelectPrimitive.Root>
    </InfiniteSelectContext.Provider>
  );
}

export default InfiniteSelectRoot;
