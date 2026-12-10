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
  className?: string;
  onClick?: (e: MouseEvent<HTMLElement>) => void;
}
