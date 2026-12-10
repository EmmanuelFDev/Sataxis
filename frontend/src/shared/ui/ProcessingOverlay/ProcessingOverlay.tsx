import { useEffect, useState, type ReactNode } from 'react';
import { Loader2 } from 'lucide-react';
import { cn } from '@/lib/utils';

export interface ProcessingOverlayProps {
  messages?: readonly ReactNode[];
  intervalMs?: number;
  className?: string;
}
const DEFAULT_MESSAGES = ['Procesando información…'] as const;

/**
 * Capa visual para procesos de resolución que deben continuar montados debajo.
 * No sustituye ni desmonta el contenido: evita exponer estados intermedios
 * mientras la navegación o selección termina de resolverse.
 */
export function ProcessingOverlay({
  messages = DEFAULT_MESSAGES,
  intervalMs = 1_800,
  className,
}: ProcessingOverlayProps) {
  const [messageIndex, setMessageIndex] = useState(0);
  const availableMessages = messages.length > 0 ? messages : DEFAULT_MESSAGES;

  useEffect(() => {
    setMessageIndex(0);
  }, [messages]);

  useEffect(() => {
    if (availableMessages.length < 2) return undefined;

    const timer = window.setInterval(() => {
      setMessageIndex((current) => (current + 1) % availableMessages.length);
    }, intervalMs);

    return () => window.clearInterval(timer);
  }, [availableMessages.length, intervalMs]);

  return (
    <div
      className={cn(
        'absolute inset-0 z-40 flex min-h-0 w-full flex-col items-center justify-center gap-3 bg-background/95 px-6 text-center text-secondary-color backdrop-blur-[1px] select-none',
        className,
      )}
      role="status"
      aria-live="polite"
      aria-label="Procesando información"
    >
      <Loader2 className="size-6 animate-spin" aria-hidden="true" />
      <span className="min-h-4 text-xs font-medium text-subtitle-color">
        {availableMessages[messageIndex % availableMessages.length]}
      </span>
    </div>
  );
}
