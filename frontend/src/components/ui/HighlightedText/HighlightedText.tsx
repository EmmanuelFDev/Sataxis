import React from 'react';
import { cn } from '@/lib/utils';
import type { HighlightedTextProps } from './HighlightedText.types';

export const HighlightedText: React.FC<HighlightedTextProps> = ({
  children,
  label,
  icon,
  image,
  href,
  target,
  rel,
  title,
  mono = false,
  maxWidth,
  className = '',
  onClick,
}) => {
  const content = children ?? label;
  const computedTitle = title || (typeof content === 'string' ? content : undefined);

  const baseClasses = cn(
    'inline-flex h-5.5 min-w-0 max-w-[200px] shrink items-center gap-1.5 rounded-md border border-slate-200/80 bg-slate-50/90 px-1.5 py-0.5 text-[11.5px] font-medium text-slate-700 shadow-2xs transition-colors duration-150 hover:bg-muted/90 align-baseline select-none',
    onClick || href ? 'cursor-pointer hover:bg-slate-200/80' : 'cursor-default',
    mono && 'font-mono',
    className
  );

  const media = (
    <>
      {image ? (
        <img
          src={image}
          alt=""
          className="size-3 rounded-[2.5px] object-cover shrink-0"
        />
      ) : icon ? (
        <span className="size-3 flex items-center justify-center shrink-0">
          {icon}
        </span>
      ) : null}
    </>
  );

  const textNode = (
    <span
      className="truncate block max-w-full"
      style={maxWidth ? { maxWidth } : undefined}
    >
      {content}
    </span>
  );

  if (href) {
    return (
      <a
        href={href}
        target={target ?? '_blank'}
        rel={rel ?? 'noreferrer'}
        title={computedTitle}
        onClick={onClick}
        className={baseClasses}
      >
        {media}
        {textNode}
      </a>
    );
  }

  return (
    <span
      role={onClick ? 'button' : undefined}
      tabIndex={onClick ? 0 : undefined}
      title={computedTitle}
      onClick={onClick}
      onKeyDown={(e) => {
        if (onClick && (e.key === 'Enter' || e.key === ' ')) {
          e.preventDefault();
          onClick(e as any);
        }
      }}
      className={baseClasses}
    >
      {media}
      {textNode}
    </span>
  );
};

export default HighlightedText;
