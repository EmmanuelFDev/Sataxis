import type { ReactNode } from "react";

export type ToolChipIconType =
  | "think"
  | "write"
  | "run"
  | "read"
  | "search"
  | "check"
  | ReactNode;

export interface ToolChipDetailLine {
  text: string;
  tone?: "add" | "del" | "info" | "warn";
}

export interface ToolChipRow {
  id?: string;
  icon?: ToolChipIconType;
  label: string;
  chip: string;
  mono?: boolean;
  detailMono?: boolean;
  detail?: ToolChipDetailLine[];
  defaultOpen?: boolean;
  onClickRow?: (row: ToolChipRow) => void;
  onClickChip?: (row: ToolChipRow) => void;
}

export interface ToolChipFile {
  file: string;
  add?: number;
  del?: number;
  onClick?: (file: ToolChipFile) => void;
}

// Backwards compatibility alias
export type ToolChipDiff = ToolChipFile;

export interface ToolChipsProps {
  /** Summary title on collapsed header (e.g. "4 tool calls, 2 messages") */
  title?: string;
  /** List of tool execution rows */
  rows?: ToolChipRow[];
  /** Summary files at bottom */
  files?: ToolChipFile[];
  /** Alias for files (backwards compatibility) */
  diffs?: ToolChipFile[];
  /** Whether to show the bottom files pills section (default: true) */
  showFiles?: boolean;
  /** Alias for showFiles */
  showDiffs?: boolean;
  /** Maximum number of file pills visible before collapsing behind '+X more' (default: 3) */
  maxVisibleFiles?: number;
  /** Alias for maxVisibleFiles */
  maxVisibleDiffs?: number;
  /** Additional count of extra files if not passed in files list */
  moreFilesCount?: number;
  /** Alias for moreFilesCount */
  moreDiffsCount?: number;
  /** Callback when '+X more' is clicked */
  onMoreFilesClick?: () => void;
  /** Alias for onMoreFilesClick */
  onMoreDiffsClick?: () => void;
  /** Step delay in milliseconds for progressive rendering animation */
  stepMs?: number;
  /** If false, renders all rows immediately without step animation */
  autoAnimate?: boolean;
  /** Default open state of the main container */
  defaultOpen?: boolean;
  /** Controlled open state of the main container */
  open?: boolean;
  /** Callback when main open state changes */
  onOpenChange?: (open: boolean) => void;
  /** Key to reset animation sequence */
  resetKey?: string | number;
  /** Extra CSS classes */
  className?: string;
  /** Extra inline styles */
  style?: React.CSSProperties;
}
