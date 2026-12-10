import { useEffect, useRef } from 'react';
import { notifyError } from '@/shared/hooks/useToastNotification';

interface ReportCatalogErrorProps {
  error: string;
  onRetry: () => void;
}

export function ReportCatalogError({ error, onRetry }: ReportCatalogErrorProps) {
  const retryRef = useRef(onRetry);

  useEffect(() => {
    retryRef.current = onRetry;
  }, [onRetry]);

  useEffect(() => {
    if (!error) return;
    notifyError(
      error,
      'No se pudo completar la consulta',
      8_000,
      'report-catalog-error',
      { presentation: 'toast' },
      { label: 'Reintentar', onClick: () => retryRef.current() },
    );
  }, [error]);

  return null;
}
