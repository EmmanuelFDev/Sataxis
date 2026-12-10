import type { FormEventHandler, ReactNode } from 'react';
import { FilterBar } from './FilterBar';
import { PillGroup, type PillFilterGroup } from './PillGroup';
import { ExpandableSearchInput } from '../Inputs/ExpandableSearchInput';

export interface EntityFilterBarProps {
  searchValue: string;
  onSearchChange: (value: string) => void;
  onSearch?: (value: string) => void;
  onSubmit: FormEventHandler<HTMLFormElement>;
  placeholder?: string;
  loading?: boolean;
  filterGroups?: PillFilterGroup | PillFilterGroup[];
  children?: ReactNode;
  submitLabel?: string;
  showSearch?: boolean;
}

export function EntityFilterBar({
  searchValue,
  onSearchChange,
  onSearch,
  onSubmit,
  placeholder = "Buscar...",
  loading = false,
  filterGroups,
  children,
  showSearch = false,
}: EntityFilterBarProps) {
  return (
    <form className="px-0" onSubmit={onSubmit}>
      <FilterBar
        left={filterGroups ? <PillGroup groups={filterGroups} /> : null}
        right={
          <div className="entityFilterBarActions personFilterBarActions">
            {showSearch && (
              <ExpandableSearchInput
                value={searchValue}
                onSearchChange={onSearchChange}
                onSearch={onSearch}
                placeholder={placeholder}
                expandTrigger="click"
                searchMode="submit"
                disabled={loading}
              />
            )}
            {children}
          </div>
        }
      />
    </form>
  );
}
