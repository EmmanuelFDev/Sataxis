import React, { useMemo } from 'react';
import { AccessSynchronizationPrerequisites } from '@/shared/governed-operations/AccessSynchronizationPrerequisites';
import {
  LabelAccordion,
  LinearPropertyRow,
} from '@/shared/ui/LabelAccordion/LabelAccordion';
import { CodeBlock } from '@/shared/ui/CodeBlock/CodeBlock';
import { Pill } from '@/shared/ui/Pill/Pill';
import { executionResultSummary } from '@/shared/utils/executionResultSummary';
import { technicalJsonForDisplay } from '@/utils/display';
import type { WorkerQueueItem } from '../../domain/workerOperation.types';
import { translateStatus } from '../../domain/workerOperationPresentation';
import { PolicyReconciliationResult } from '../PolicyReconciliationResult';
import { RecipientRetentionReviewResult } from '../RecipientRetentionReviewResult';
import { readPolicyReconciliationResult } from '../../domain/policyReconciliationResult';
import {
  Activity,
  CheckCircle2,
  AlertCircle,
  FileCode,
  User,
  Shield,
  Server,
  Calendar,
  HelpCircle,
} from 'lucide-react';

export interface WorkerOperationResultTabProps {
  item: WorkerQueueItem;
}

export const WorkerOperationResultTab: React.FC<WorkerOperationResultTabProps> = ({ item }) => {
  const payload = useMemo(() => parseObject(item.payloadJson), [item.payloadJson]);
  const hasPolicyResult = useMemo(
    () => Boolean(readPolicyReconciliationResult(item.resultJson)),
    [item.resultJson]
  );

  const requestRows = useMemo(() => {
    return [
      {
        label: 'Acción',
        icon: <Activity className="w-3.5 h-3.5" />,
        value: item.operationLabel,
      },
      {
        label: 'Identidad',
        icon: <User className="w-3.5 h-3.5" />,
        value: pick(payload, 'personName', 'persona', 'person', 'displayName'),
      },
      {
        label: 'Cuenta',
        icon: <User className="w-3.5 h-3.5" />,
        value: pick(payload, 'accountName', 'account', 'username', 'cuenta'),
      },
      {
        label: 'Rol / Permiso',
        icon: <Shield className="w-3.5 h-3.5" />,
        value: [
          pick(payload, 'roleName', 'role', 'rol', 'laborRoleName'),
          pick(payload, 'permissionName', 'permission', 'permiso'),
        ]
          .filter(Boolean)
          .join(' · '),
      },
      {
        label: 'Plataforma / Conector',
        icon: <Server className="w-3.5 h-3.5" />,
        value: [
          pick(payload, 'platform', 'platformType', 'plataforma'),
          pick(payload, 'connectorName', 'connector', 'conector'),
        ]
          .filter(Boolean)
          .join(' · '),
      },
      {
        label: 'Vigencia',
        icon: <Calendar className="w-3.5 h-3.5" />,
        value: buildValidity(payload),
      },
      {
        label: 'Motivo',
        icon: <HelpCircle className="w-3.5 h-3.5" />,
        value: pick(payload, 'reason', 'motivo'),
      },
    ].filter((row) => Boolean(row.value));
  }, [payload, item.operationLabel]);

  const hasChildren = Boolean(item.childSummary?.total);
  const resultFallback =
    item.status === 'Failed'
      ? item.errorMessage || 'Trabajo fallido sin resultado registrado.'
      : item.status === 'Completed'
        ? hasChildren
          ? 'El trabajo padre finalizó correctamente. La reconciliación de sus trabajos hijos se informa en el progreso general.'
          : 'Trabajo finalizado correctamente sin resumen funcional adicional.'
        : 'Sin resultado registrado todavía.';

  const resultMessage = useMemo(() => {
    return executionResultSummary(item.resultJson, resultFallback);
  }, [item.resultJson, resultFallback]);

  const errorDetail = item.errorMessage || '';

  return (
    <div className="grid grid-cols-1 gap-6">
      {item.jobType === 'AccountRecipientRetentionReview' && <RecipientRetentionReviewResult item={item} />}
      {!item.administrativeClosure && <AccessSynchronizationPrerequisites items={item.synchronizationPrerequisites} />}
      {/* Solicitud */}
      <LabelAccordion
        title="Qué va a hacer (Resumen de la solicitud)"
        defaultOpen
      >
        {requestRows.length > 0 ? (
          <div>
            {requestRows.map((row) => (
              <LinearPropertyRow
                key={row.label}
                label={row.label}
                icon={row.icon}
              >
                {row.value}
              </LinearPropertyRow>
            ))}
          </div>
        ) : (
          <p className="text-xs text-secondary-color py-1">
            {item.progressMessage || 'Trabajo batch pendiente de detalle funcional.'}
          </p>
        )}

        <details className="pt-2 mt-1  group">
          <summary className="cursor-pointer text-xs font-medium text-secondary-color hover:text-primary-color select-none">
            Ver detalle técnico
          </summary>
          <div className="mt-2">
            <CodeBlock
              code={technicalJsonForDisplay(item.payloadJson)}
              language="json"
              filename="Payload JSON"
              wrapLines
            />
          </div>
        </details>
      </LabelAccordion>

      {/* Resultado de la ejecución */}
      <LabelAccordion
        title="Resultado de la ejecución"
        defaultOpen
      >
        {hasPolicyResult ? (
          <PolicyReconciliationResult value={item.resultJson} />
        ) : (
          <div>
            {item.status && (
              <LinearPropertyRow
                label="Estado"
                icon={<CheckCircle2 className="w-3.5 h-3.5" />}
              >
                <Pill variant="slate" className="text-[10px] w-fit">
                  {translateStatus(item.status)}
                </Pill>
              </LinearPropertyRow>
            )}

            <LinearPropertyRow
              label="Detalle"
              icon={<FileCode className="w-3.5 h-3.5" />}
              alignTop
            >
              <p className="leading-relaxed">{resultMessage}</p>
            </LinearPropertyRow>
          </div>
        )}

        <details className="pt-2 mt-1  group">
          <summary className="cursor-pointer text-xs font-medium text-secondary-color hover:text-primary-color select-none">
            Ver detalle técnico
          </summary>
          <div className="mt-2">
            <CodeBlock
              code={technicalJsonForDisplay(item.resultJson)}
              language="json"
              filename="Result JSON"
              wrapLines
            />
          </div>
        </details>
      </LabelAccordion>

      {/* Error registrado si falló */}
      {item.status === 'Failed' && (
        <LabelAccordion
          title="Error Registrado"
          icon={<AlertCircle className="w-3.5 h-3.5 text-rose-500" />}
          defaultOpen={false}
        >
          {errorDetail ? (
            <div className="space-y-2 pt-1">
              <p className="text-xs text-secondary-color">
                La ejecución informó un error durante el procesamiento. El mensaje original se conserva para diagnóstico.
              </p>
              <CodeBlock
                code={errorDetail}
                language="text"
                filename="Mensaje original del error"
                wrapLines
              />
            </div>
          ) : (
            <p className="text-xs text-secondary-color italic py-1">
              Trabajo fallido sin detalle de error registrado.
            </p>
          )}
        </LabelAccordion>
      )}
    </div>
  );
};

function parseObject(value: string): Record<string, unknown> {
  if (!value) return {};
  try {
    const parsed = JSON.parse(value);
    return parsed && typeof parsed === 'object' && !Array.isArray(parsed)
      ? (parsed as Record<string, unknown>)
      : {};
  } catch {
    return {};
  }
}

function pick(source: Record<string, unknown>, ...keys: string[]): string {
  for (const key of keys) {
    const val = source[key];
    if (val !== undefined && val !== null && String(val).trim()) {
      return String(val);
    }
  }
  return '';
}

function buildValidity(source: Record<string, unknown>): string {
  const noExpiration = pick(source, 'noExpiration', 'sinVencimiento');
  if (noExpiration === 'true') return 'Sin vencimiento';
  const from = pick(source, 'validFrom', 'vigenteDesde');
  const until = pick(source, 'validUntil', 'expiresAt', 'vigenteHasta');
  if (from || until) {
    return `${from ? `Desde ${from}` : ''}${from && until ? ' · ' : ''}${until ? `Hasta ${until}` : 'Sin vencimiento'
      }`;
  }
  return '';
}
