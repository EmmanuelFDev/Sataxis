import { type ReactNode } from 'react';
import { useHistoryEntryViewState } from '@/shared/hooks/useHistoryEntryViewState';
import { cn } from '@/lib/utils';
import { MinimalAccordionSection } from '@/shared/ui/MinimalAccordion/MinimalAccordion';

export interface AccountMinimalAccordionItemProps {
  title: ReactNode;
  icon?: ReactNode;
  action?: ReactNode;
  defaultOpen?: boolean;
  historyStateKey?: string;
  children: ReactNode;
  contentClassName?: string;
}

/** Composición local del acordeón minimal para los listados del detalle de Cuenta. */
export function AccountMinimalAccordionItem({
  title,
  icon,
  action,
  defaultOpen = false,
  historyStateKey,
  children,
  contentClassName = '',
}: AccountMinimalAccordionItemProps) {
  const [isOpen, setIsOpen] = useHistoryEntryViewState(historyStateKey ?? 'account:accordion', defaultOpen, Boolean(historyStateKey));

  return (
    <div className="relative">
      <MinimalAccordionSection
        title={title}
        icon={icon}
        action={(
          <div className="flex items-center gap-2">
            {action}
            <button
              type="button"
              onClick={() => setIsOpen((current) => !current)}
              aria-expanded={isOpen}
              aria-label={isOpen ? 'Contraer detalle' : 'Expandir detalle'}
              className="flex size-6 shrink-0 items-center justify-center text-placeholder-color transition-colors hover:text-primary-color"
            >
              <span
                className={cn(
                  'sidebarTriangle inline-block select-none transition-transform duration-150 ease-out',
                  isOpen ? 'rotate-90 text-secondary-color' : 'rotate-0'
                )}
                style={{ fontSize: 13, lineHeight: 1 }}
                aria-hidden="true"
              >
                ▸
              </span>
            </button>
          </div>
        )}
        isOpen={isOpen}
        onToggle={setIsOpen}
        className="[&>div:first-child]:!mb-0 [&>div:first-child>button]:min-w-0 [&>div:first-child>button]:flex-1 [&>div:first-child>button]:text-left [&>div:first-child>button>.sidebarTriangle]:hidden [&>div:first-child>button>span:not(.sidebarTriangle)]:min-w-0 [&>div:first-child>button>span:not(.sidebarTriangle)]:flex-1"
      >
        <div className={contentClassName}>{children}</div>
      </MinimalAccordionSection>
      <span
        aria-hidden="true"
        className="absolute inset-x-2.5 bottom-0 h-px bg-gradient-to-r from-transparent via-border-soft to-transparent"
      />
    </div>
  );
}
