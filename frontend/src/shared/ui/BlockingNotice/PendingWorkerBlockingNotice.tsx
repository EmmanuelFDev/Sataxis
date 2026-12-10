import type { ReactNode } from 'react';
import { BlockingNotice } from './BlockingNotice';

export interface PendingWorkerBlockingNoticeProps {
  deletionPending?: boolean;
  modelChangePending?: boolean;
  entityLabel?: string;
  title?: ReactNode;
  message?: ReactNode;
}
/**
 * Resuelve y presenta el bloqueo común de edición mientras el Worker procesa
 * una eliminación o un cambio de modelo pendiente.
 */
export function PendingWorkerBlockingNotice({
  deletionPending = false,
  modelChangePending = false,
  entityLabel = 'El registro',
  title = 'Modificación bloqueada',
  message,
}: PendingWorkerBlockingNoticeProps) {
  if (!deletionPending && !modelChangePending) return null;

  const defaultMessage = deletionPending
    ? `${entityLabel} no puede modificarse hasta que el Worker procese la eliminación pendiente.`
    : `${entityLabel} no puede modificarse hasta que el Worker procese el cambio de modelo pendiente.`;

  return (
    <BlockingNotice title={title}>
      {message ?? defaultMessage}
    </BlockingNotice>
  );
}
