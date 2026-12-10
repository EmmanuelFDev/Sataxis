import type { ReactNode } from "react";

export interface StreamingTextToken {
  text: string;
  cite?: boolean;
  citeIndex?: number;
}

export interface StreamingTextSource {
  name: string;
  domain: string;
  href?: string;
  image?: string;
  icon?: ReactNode;
}

export interface StreamingTextAction {
  key: string;
  icon: ReactNode;
  label?: string;
  onClick?: () => void;
}

export interface StreamingTextProps {
  /** Plain text string to stream automatically */
  text?: string;
  /** Custom tokens with citation markers */
  tokens?: StreamingTextToken[];
  /** Sources referenced in citations */
  sources?: StreamingTextSource[];
  /** Follow up suggestions */
  followUps?: string[];
  /** Custom actions row */
  actions?: StreamingTextAction[];
  /** Callback when follow-up is clicked */
  onFollowUpClick?: (followUp: string, index: number) => void;
  /** Callback when action is clicked */
  onActionClick?: (actionKey: string) => void;
  /** Speed per word in milliseconds */
  wordMs?: number;
  /** Delay before looping when autoLoop is enabled */
  holdMs?: number;
  /** Whether to loop the animation continuously */
  autoLoop?: boolean;
  /** Callback when streaming finishes */
  onComplete?: () => void;
  /** Key to reset animation sequence */
  resetKey?: string | number;
  /** Optional container className */
  className?: string;
  /** Optional container style */
  style?: React.CSSProperties;
}
