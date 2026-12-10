import type { ReactNode, MouseEvent } from 'react';

export interface HighlightedTextProps {
  children?: ReactNode;
  label?: string;
  icon?: ReactNode;
  image?: string;
  href?: string;
  target?: string;
  rel?: string;
  title?: string;
  mono?: boolean;
  maxWidth?: string;
  className?: string;
  onClick?: (e: MouseEvent<HTMLElement>) => void;
}
