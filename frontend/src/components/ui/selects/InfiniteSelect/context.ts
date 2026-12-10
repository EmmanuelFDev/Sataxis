import { createContext, useContext } from "react";

export interface InfiniteSelectContextType {
  searchTerm: string;
  setSearchTerm: (term: string) => void;
  isLoading: boolean;
  isFetchingNextPage: boolean;
  hasNextPage: boolean;
  fetchNextPage: () => void;
  selectedLabel?: string;
  value: string;
}

export const InfiniteSelectContext = createContext<InfiniteSelectContextType | null>(null);

export function useInfiniteSelectContext() {
  const context = useContext(InfiniteSelectContext);
  if (!context) {
    throw new Error("useInfiniteSelectContext must be used within an InfiniteSelectRoot");
  }
  return context;
}
