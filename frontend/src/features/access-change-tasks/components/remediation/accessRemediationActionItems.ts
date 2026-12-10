import {
  AlertTriangle, Check, CheckCheck, FileCheck, Pencil, RotateCcw, RotateCw, Search, Send,
  ShieldAlert, UserCheck, X, type LucideIcon
} from 'lucide-react';
import { evaluateRemediationCapabilities } from '../../domain/accessRemediationTask.capabilities';
import { remediationQueuePresentation } from '../../domain/accessRemediationTask.presentation';
import type { AccessRemediationActionKind, AccessRemediationTask } from '../../domain/accessRemediationTask.types';

export interface AccessRemediationActionItem {
  action: AccessRemediationActionKind;
  label: string;
  Icon: LucideIcon;
  disabled: boolean;
  tooltip: string;
  className?: string;
}

/** La ficha completa y el estado contextual comparten las mismas acciones autorizadas. */
export function accessRemediationActionItems(task: AccessRemediationTask): AccessRemediationActionItem[] {
  const caps = evaluateRemediationCapabilities(task);
  const items: AccessRemediationActionItem[] = [];
  const add = (action: AccessRemediationActionKind, label: string, Icon: LucideIcon, allowed: boolean, className?: string) => {
    if (allowed) items.push({ action, label, Icon, disabled: false, tooltip: label, className });
  };
  const positive = 'text-emerald-600 hover:text-emerald-700 ';
  const negative = 'text-rose-500 hover:text-rose-600 ';
  add('assign', 'Asignar responsable', UserCheck, caps.canAssign.allowed);
  add('provide-reason', 'Registrar Motivo', Pencil, task.canSupplyOperationReason === true);
  add('approve', 'Aprobar', Check, caps.canApprove.allowed);
  add('reject', 'Rechazar', X, caps.canReject.allowed);
  if (caps.canQueue.allowed || task.actionCapabilities?.canQueue.visible === true) {
    const queue = remediationQueuePresentation(task);
    items.push({
      action: 'queue', label: queue.label,
      Icon: queue.retry ? RotateCw : Send, disabled: !caps.canQueue.allowed,
      tooltip: caps.canQueue.blockReason || queue.title
    });
  }
  add('observe', 'Consultar sin modificar', Search, caps.canObserve.allowed);
  add('resolve-manual', 'Resolver fallo manual', Search, caps.canObserve.allowed && task.canResolveManualFailure === true);
  add('recover-sap', 'Resolver resultado SAP', Search, caps.canRecoverSap.allowed);
  add('manual', 'Registrar ejecución manual', FileCheck, caps.canCompleteManual.allowed);
  add('exception', 'Registrar excepción', ShieldAlert, caps.canRegisterException.allowed);
  add('verify-success', 'Verificación correcta', CheckCheck, caps.canVerify.allowed, positive);
  add('verify-failure', 'Verificación fallida', AlertTriangle, caps.canVerify.allowed, negative);
  add('recalculate', 'Recalcular', RotateCw, caps.canRecalculate.allowed);
  add('reopen', 'Reabrir operación', RotateCcw, caps.canReopen.allowed);
  return items;
}
