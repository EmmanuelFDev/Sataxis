import { GovernedOperationStatusCell } from '@/shared/ui/GovernedOperationStatusPill/GovernedOperationStatusCell';
import { entityOperationMetadataSchema, visibleEntityOperations } from '@/shared/governed-operations/governedEntityState';
import { Link } from 'react-router-dom';
import { useEffect, useState } from 'react';
import { SortableHeader, nextColumnSort, type ColumnSort } from '../../../shared/ui/DataTable/SortableHeader';
import { Pagination } from '../../../shared/ui/Pagination/Pagination';
import { orderCampaignList } from '../domain/campaignListOrdering';
import { sataxisAlert, sataxisPrompt } from '../../dialogs/SataxisDialogs';
import { createDeletionToastMessages } from '@/shared/deletion';
import { getAccessApprovalPolicy } from '../../access-approval-policy/api/accessApprovalPolicyRepository';
import { useActionExecutionPolicy } from '@/features/access-approval-policy/hooks/useActionExecutionPolicy';
import { confirmOperationReason } from '@/shared/governed-operations/confirmOperationReason';
import { dateTime, number, scopeLabel, statusLabel, text } from '../domain/campaignPresentation';
import { systemTimeZoneLabel, useSystemTimeZone, utcToSystemDateTimeInput } from '../../../services/systemTimeZone';
import { useDisplayTimeZone } from '../../../services/displayTimeZone';
import { useCampaignsContext } from '../context/CampaignsContext';
import { hasActiveGovernedOperationWork, type GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import { useToastNotification } from '@/shared/hooks/useToastNotification';
import { governedDeleteResultFeedback } from '@/features/access-approval-policy/domain/actionExecutionPolicyDecision';
import { certificationCampaignEditorNavigation } from '@/features/certification-process/domain/certificationCampaignsNavigation';

function normalizeWeekDay(value: string) {
  return ({ sunday: 'Sunday', domingo: 'Sunday', monday: 'Monday', lunes: 'Monday', tuesday: 'Tuesday', martes: 'Tuesday', wednesday: 'Wednesday', miércoles: 'Wednesday', miercoles: 'Wednesday', thursday: 'Thursday', jueves: 'Thursday', friday: 'Friday', viernes: 'Friday', saturday: 'Saturday', sábado: 'Saturday', sabado: 'Saturday' } as Record<string, string>)[value.trim().toLowerCase()];
}

function normalizeWeekOrdinal(value: string) {
  return ({ first: 'First', primero: 'First', primer: 'First', second: 'Second', segundo: 'Second', third: 'Third', tercero: 'Third', tercer: 'Third', fourth: 'Fourth', cuarto: 'Fourth', last: 'Last', último: 'Last', ultimo: 'Last' } as Record<string, string>)[value.trim().toLowerCase()];
}

function validLocalDate(value: string) {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(value);
  if (!match) return false;
  const [, year, month, day] = match.map(Number);
  const parsed = new Date(Date.UTC(year, month - 1, day));
  return parsed.getUTCFullYear() === year && parsed.getUTCMonth() === month - 1 && parsed.getUTCDate() === day;
}

function validLocalDateTime(value: string) {
  const match = /^(\d{4}-\d{2}-\d{2})T(\d{2}):(\d{2})$/.exec(value);
  return Boolean(match && validLocalDate(match[1]) && Number(match[2]) <= 23 && Number(match[3]) <= 59);
}

export function CampaignsTable() {
  const { notifyPromise } = useToastNotification();
  const deleteReasonPolicy = useActionExecutionPolicy({ entityType: 'CertificationCampaign', operationType: 'Delete' });
  const systemTimeZoneQuery = useSystemTimeZone();
  const systemTimeZone = systemTimeZoneQuery.data;
  const displayTimeZone = useDisplayTimeZone();
  const {
    campaigns,
    executeCampaign,
    scheduleDraftCampaign,
    scheduleDraftRecurrence,
    reprogramCampaign,
    reprogramRecurrence,
    cancelScheduledCampaign,
    deleteCampaign,
    controlRecurrence,
    loading,
    runningId,
    changingId,
  } = useCampaignsContext();
  const [sort, setSort] = useState<ColumnSort | null>(null);
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  useEffect(() => { setPage(previous => Math.min(previous, Math.max(1, Math.ceil(campaigns.length / pageSize)))); }, [campaigns.length, pageSize]);
  const rows = orderCampaignList(campaigns, sort).slice((page - 1) * pageSize, page * pageSize);
  const changeSort = (field: string) => { setPage(1); setSort(previous => nextColumnSort(previous, field)); };

  async function requestSchedule(campaign: Record<string, unknown>) {
    if (!systemTimeZone) return;
    const currentStart = utcToSystemDateTimeInput(new Date(), systemTimeZone.ianaId);
    const configuredStart = String(campaign.configuredStartAt ?? campaign.ConfiguredStartAt ?? '');
    const defaultStart = validLocalDateTime(configuredStart) && configuredStart >= currentStart
      ? configuredStart
      : currentStart;
    const startAt = await sataxisPrompt(`Fecha y hora programada (AAAA-MM-DDTHH:mm) · ${systemTimeZoneLabel(systemTimeZone)}`, defaultStart, { title: 'Programar campaña', confirmLabel: 'Continuar' });
    if (startAt === null) return;
    if (!validLocalDateTime(startAt) || startAt < utcToSystemDateTimeInput(new Date(), systemTimeZone.ianaId)) {
      await sataxisAlert('Ingresá una fecha y hora del minuto actual o futura.', { title: 'Dato inválido', tone: 'danger' });
      return;
    }
    void scheduleDraftCampaign(campaign, startAt);
  }

  async function requestReprogram(campaign: Record<string, unknown>) {
    if (!systemTimeZone) return;
    const currentStartValue = String(campaign.startDate ?? campaign.StartDate ?? '');
    const currentStart = currentStartValue ? utcToSystemDateTimeInput(currentStartValue, systemTimeZone.ianaId) : '';
    const startAt = await sataxisPrompt(`Nueva fecha y hora programada (AAAA-MM-DDTHH:mm) · ${systemTimeZoneLabel(systemTimeZone)}`, currentStart, { title: 'Reprogramar campaña' });
    if (startAt === null) return;
    if (!validLocalDateTime(startAt)) {
      await sataxisAlert('Ingresá una fecha y hora programada válida.', { title: 'Dato inválido', tone: 'danger' });
      return;
    }
    const reason = await sataxisPrompt('Motivo obligatorio de la reprogramación', '', { title: 'Reprogramar campaña', confirmLabel: 'Reprogramar' });
    if (reason === null) return;
    if (!reason.trim()) {
      await sataxisAlert('Ingresá el motivo de la reprogramación.', { title: 'Dato obligatorio', tone: 'danger' });
      return;
    }
    void reprogramCampaign(campaign, startAt, reason.trim());
  }

  async function requestReprogramRecurrence(campaign: Record<string, unknown>) {
    if (!systemTimeZone) return;
    const frequencyInput = await sataxisPrompt('Frecuencia: Daily (diaria), Weekly (semanal), Monthly (mensual) o Annual (anual)', String(campaign.recurrenceFrequency ?? campaign.RecurrenceFrequency ?? 'Monthly'), { title: 'Reprogramar recurrencia' });
    if (frequencyInput === null) return;
    const frequency = ({ daily: 'Daily', diaria: 'Daily', weekly: 'Weekly', semanal: 'Weekly', monthly: 'Monthly', mensual: 'Monthly', annual: 'Annual', anual: 'Annual' } as Record<string, string>)[frequencyInput.trim().toLowerCase()];
    if (!frequency) {
      await sataxisAlert('Ingresá una frecuencia admitida.', { title: 'Dato inválido', tone: 'danger' });
      return;
    }
    let weekDay: string | undefined;
    let dayMode: string | undefined;
    let dayOfMonth: number | undefined;
    let weekOrdinal: string | undefined;
    let monthInterval = 1;
    let month: number | undefined;
    if (frequency === 'Weekly') {
      const value = await sataxisPrompt('Día: Monday, Tuesday, Wednesday, Thursday, Friday, Saturday o Sunday', String(campaign.recurrenceWeekDay ?? campaign.RecurrenceWeekDay ?? 'Monday'), { title: 'Reprogramar recurrencia' });
      if (value === null) return;
      weekDay = normalizeWeekDay(value);
      if (!weekDay) { await sataxisAlert('Ingresá un día de la semana válido.', { title: 'Dato inválido', tone: 'danger' }); return; }
    }
    if (frequency === 'Monthly' || frequency === 'Annual') {
      const modeInput = await sataxisPrompt('Forma del día: DayOfMonth (día numérico) o Relative (día relativo)', String(campaign.recurrenceDayMode ?? campaign.RecurrenceDayMode ?? 'DayOfMonth'), { title: 'Reprogramar recurrencia' });
      if (modeInput === null) return;
      dayMode = ({ dayofmonth: 'DayOfMonth', dia: 'DayOfMonth', relative: 'Relative', relativo: 'Relative' } as Record<string, string>)[modeInput.trim().toLowerCase()];
      if (!dayMode) { await sataxisAlert('Ingresá una forma de día válida.', { title: 'Dato inválido', tone: 'danger' }); return; }
      if (dayMode === 'DayOfMonth') {
        const dayText = await sataxisPrompt('Día del mes (1 a 31)', String(campaign.recurrenceDayOfMonth ?? campaign.RecurrenceDayOfMonth ?? 1), { title: 'Reprogramar recurrencia' });
        if (dayText === null) return;
        dayOfMonth = Number(dayText);
        if (!Number.isInteger(dayOfMonth) || dayOfMonth < 1 || dayOfMonth > 31) { await sataxisAlert('Ingresá un día entre 1 y 31.', { title: 'Dato inválido', tone: 'danger' }); return; }
      } else {
        const ordinalInput = await sataxisPrompt('Semana: First, Second, Third, Fourth o Last', String(campaign.recurrenceWeekOrdinal ?? campaign.RecurrenceWeekOrdinal ?? 'First'), { title: 'Reprogramar recurrencia' });
        if (ordinalInput === null) return;
        weekOrdinal = normalizeWeekOrdinal(ordinalInput);
        if (!weekOrdinal) { await sataxisAlert('Ingresá una semana del mes válida.', { title: 'Dato inválido', tone: 'danger' }); return; }
        const dayInput = await sataxisPrompt('Día relativo: Monday, Tuesday, Wednesday, Thursday, Friday, Saturday o Sunday', String(campaign.recurrenceWeekDay ?? campaign.RecurrenceWeekDay ?? 'Monday'), { title: 'Reprogramar recurrencia' });
        if (dayInput === null) return;
        weekDay = normalizeWeekDay(dayInput);
        if (!weekDay) { await sataxisAlert('Ingresá un día de la semana válido.', { title: 'Dato inválido', tone: 'danger' }); return; }
      }
    }
    if (frequency === 'Monthly') {
      const intervalText = await sataxisPrompt('Intervalo: 1 mensual, 2 bimestral, 3 trimestral, 4 cuatrimestral o 6 semestral', String(campaign.recurrenceMonthInterval ?? campaign.RecurrenceMonthInterval ?? 1), { title: 'Reprogramar recurrencia' });
      if (intervalText === null) return;
      monthInterval = Number(intervalText);
      if (![1, 2, 3, 4, 6].includes(monthInterval)) { await sataxisAlert('Ingresá un intervalo mensual válido.', { title: 'Dato inválido', tone: 'danger' }); return; }
    }
    if (frequency === 'Annual' || (frequency === 'Monthly' && monthInterval > 1)) {
      const monthText = await sataxisPrompt(frequency === 'Annual' ? 'Mes (1 a 12)' : 'Mes de inicio (1 a 12)', String(campaign.recurrenceMonth ?? campaign.RecurrenceMonth ?? 1), { title: 'Reprogramar recurrencia' });
      if (monthText === null) return;
      month = Number(monthText);
      if (!Number.isInteger(month) || month < 1 || month > 12) { await sataxisAlert('Ingresá un mes entre 1 y 12.', { title: 'Dato inválido', tone: 'danger' }); return; }
    }
    const defaultStart = utcToSystemDateTimeInput(new Date(), systemTimeZone.ianaId);
    const startLocal = await sataxisPrompt(`Fecha y hora de inicio futura (AAAA-MM-DDTHH:mm) · ${systemTimeZoneLabel(systemTimeZone)}`, defaultStart, { title: 'Reprogramar recurrencia' });
    if (startLocal === null || !validLocalDateTime(startLocal)) {
      await sataxisAlert('Ingresá una fecha y hora de inicio válida.', { title: 'Dato inválido', tone: 'danger' });
      return;
    }
    const endLocalDate = await sataxisPrompt('Fecha final opcional (AAAA-MM-DD)', '', { title: 'Reprogramar recurrencia' });
    if (endLocalDate === null) return;
    if (endLocalDate && (!validLocalDate(endLocalDate) || endLocalDate < startLocal.slice(0, 10))) {
      await sataxisAlert('La fecha final debe ser válida e igual o posterior a la fecha inicial.', { title: 'Dato inválido', tone: 'danger' });
      return;
    }
    const maxText = await sataxisPrompt('Ejecutar como máximo X veces (vacío es ilimitado)', '', { title: 'Reprogramar recurrencia' });
    if (maxText === null) return;
    const maxOccurrences = maxText ? Number(maxText) : undefined;
    if (maxOccurrences !== undefined && (!Number.isInteger(maxOccurrences) || maxOccurrences < 1 || maxOccurrences > 1200)) {
      await sataxisAlert('Ingresá una cantidad entre 1 y 1200.', { title: 'Dato inválido', tone: 'danger' });
      return;
    }
    const reason = await sataxisPrompt('Motivo obligatorio de la reprogramación', '', { title: 'Reprogramar recurrencia', confirmLabel: 'Reprogramar' });
    if (reason === null || !reason.trim()) return;
    void reprogramRecurrence(campaign, { frequency, weekDay, dayMode, dayOfMonth, weekOrdinal, monthInterval, month, startLocal, endLocalDate: endLocalDate || undefined, maxOccurrences }, reason.trim());
  }

  async function requestRecurrenceControl(campaign: Record<string, unknown>, action: 'pause' | 'resume' | 'cancel') {
    const labels = action === 'pause'
      ? { title: 'Pausar recurrencia', prompt: 'Motivo obligatorio de la pausa' }
      : action === 'resume'
        ? { title: 'Reanudar recurrencia', prompt: 'Motivo obligatorio de la reanudación' }
        : { title: 'Cancelar recurrencia', prompt: 'Motivo obligatorio de la cancelación' };
    const reason = await sataxisPrompt(labels.prompt, '', { title: labels.title, confirmLabel: labels.title });
    if (reason === null) return;
    if (!reason.trim()) {
      await sataxisAlert('Ingresá el motivo.', { title: 'Dato obligatorio', tone: 'danger' });
      return;
    }
    void controlRecurrence(campaign, action, reason.trim());
  }

  async function requestCancel(campaign: Record<string, unknown>) {
    const reason = await sataxisPrompt('Motivo obligatorio de la cancelación', '', { title: 'Cancelar programación', confirmLabel: 'Cancelar programación' });
    if (reason === null) return;
    if (!reason.trim()) {
      await sataxisAlert('Ingresá el motivo de la cancelación.', { title: 'Dato obligatorio', tone: 'danger' });
      return;
    }
    void cancelScheduledCampaign(campaign, reason.trim());
  }

  async function requestDelete(campaign: Record<string, unknown>) {
    let deleteMode: 'Immediate' | 'Governed' = 'Governed';
    let requiredApprovalCount = 0;
    try {
      const policy = await getAccessApprovalPolicy();
      const deletePolicy = policy.actionPolicies?.find(item => item.entityType === 'CertificationCampaign' && item.operationType === 'Delete');
      deleteMode = deletePolicy?.mode ?? 'Governed';
      requiredApprovalCount = Math.max(0, deletePolicy?.requiredApprovalCount ?? 0);
    } catch {
      deleteMode = 'Governed';
      requiredApprovalCount = 0;
    }
    const campaignName = text(campaign, 'Name', 'name') || 'la campaña';
    const governed = deleteMode === 'Governed';
    const requiresApproval = governed && requiredApprovalCount > 0;
    const approvalLabel = requiredApprovalCount === 1 ? '1 aprobación' : `${requiredApprovalCount} aprobaciones`;
    if (!deleteReasonPolicy.isReady || !deleteReasonPolicy.operationReasonMode) return;
    const operationReason = await confirmOperationReason('edit', {
      mode: deleteReasonPolicy.operationReasonMode,
      requiredByApproval: deleteReasonPolicy.operationReasonRequiredByApproval === true,
    }, '', () => {}, {
      title: 'Eliminar campaña de certificación',
      message: governed ? requiresApproval
        ? `¿Solicitar la eliminación de ${campaignName}? Requiere ${approvalLabel}. La campaña seguirá disponible hasta completar las aprobaciones y hasta que el Worker aplique la tarea.`
        : `¿Solicitar la eliminación de ${campaignName} sin aprobación? La tarea quedará aprobada y la campaña seguirá disponible hasta que el Worker la aplique.`
        : `¿Eliminar ${campaignName} de inmediato?`,
      confirmLabel: 'Eliminar',
    });
    if (operationReason === null) return;
    try {
      await notifyPromise(
        deleteCampaign(campaign, operationReason),
        createDeletionToastMessages<Record<string, unknown>>({
          mode: governed ? 'Governed' : 'Immediate',
          entityPhrase: 'la campaña de certificación',
          entityName: 'campaña de certificación',
          itemName: campaignName,
          successMessage: result => governedDeleteResultFeedback(
            result,
            `la campaña de certificación "${campaignName}"`,
          ).message,
        }),
      );
    } catch {
      // La notificación transitoria ya informa el error de la mutación.
    }
  }

  return (
    <section className="enterpriseCard campaign103Panel">
      <div className="cardTitle enterpriseTitle">
        <div>
          <span className="eyebrow subtleEyebrow">Campañas configuradas</span>
          <h2>Listado operativo</h2>
          <p>Una fila por campaña. La ejecución crea evidencia, reporte y desvíos auditables.</p>
          <p className="text-secondary-color">Fechas de eventos en {displayTimeZone}. Horarios de programación en {systemTimeZone?.ianaId ?? 'la zona general'}.</p>
        </div>
      </div>
      <div className="campaign103Table">
        <table>
          <thead>
            <tr>
              <SortableHeader label="Campaña" field="name" sort={sort} onSort={changeSort} />
              <SortableHeader label="Alcance" field="scope" sort={sort} onSort={changeSort} />
              <SortableHeader label="Creada por" field="createdBy" sort={sort} onSort={changeSort} />
              <SortableHeader label="Estado" field="status" sort={sort} onSort={changeSort} />
              <SortableHeader label="Inicio" field="startDate" sort={sort} onSort={changeSort} />
              <SortableHeader label="Fin" field="endDate" sort={sort} onSort={changeSort} />
              <SortableHeader label="Próxima ejecución" field="nextOccurrenceAt" sort={sort} onSort={changeSort} />
              <SortableHeader label="Última ejecución" field="lastRunAt" sort={sort} onSort={changeSort} />
              <SortableHeader label="Ítems" field="totalItems" sort={sort} onSort={changeSort} />
              <SortableHeader label="Desvíos última ejecución" field="lastRunDeviationCount" sort={sort} onSort={changeSort} />
              <SortableHeader label="Desvíos vigentes" field="currentDeviationCount" sort={sort} onSort={changeSort} />
              <th>Acciones</th>
            </tr>
          </thead>
          <tbody>
            {rows.map(campaign => {
              const id = text(campaign, 'id');
              const rawStatus = text(campaign, 'Status', 'status').toLowerCase();
              const recurrenceFrequency = text(campaign, 'RecurrenceFrequency', 'recurrenceFrequency');
              const scheduleDescription = text(campaign, 'ScheduleDescription', 'scheduleDescription') || recurrenceFrequency;
              const recurrenceStatus = text(campaign, 'RecurrenceStatus', 'recurrenceStatus').toLowerCase();
              const recurring = Boolean(recurrenceFrequency);
              const recurrenceControllable = recurrenceStatus === 'active' || recurrenceStatus === 'paused';
              const recurrencePaused = recurrenceStatus === 'paused';
              const deletionPending = Boolean(campaign.deletionPending ?? campaign.DeletionPending);
              const governedOperations = Array.isArray(campaign.governedOperations)
                ? campaign.governedOperations as GovernedOperationSummary[]
                : [];
              const pendingOperations = visibleEntityOperations(entityOperationMetadataSchema.parse(campaign));
              const governedWorkActive = governedOperations.length > 0
                ? governedOperations.some(hasActiveGovernedOperationWork)
                : deletionPending;
              const canManageValue = campaign.canManage ?? campaign.CanManage;
              const canManage = !governedWorkActive && (canManageValue === undefined ? true : Boolean(canManageValue));
              const editableValue = campaign.canEdit ?? campaign.CanEdit;
              const editable = !governedWorkActive && (editableValue === undefined ? rawStatus === 'draft' || rawStatus === 'borrador' : Boolean(editableValue));
              const editBlockReason = governedWorkActive ? 'La campaña tiene un cambio gobernado pendiente.' : text(campaign, 'EditBlockReason', 'editBlockReason') || 'Sólo se pueden editar campañas en estado Borrador.';
              const manageBlockReason = governedWorkActive ? 'La campaña tiene un cambio gobernado pendiente.' : text(campaign, 'ManageBlockReason', 'manageBlockReason') || 'No tenés permiso para modificar esta campaña.';
              const scheduled = rawStatus === 'scheduled' || rawStatus === 'programada';
              const changing = changingId === id;
              const canDeleteValue = campaign.canDelete ?? campaign.CanDelete;
              const canDelete = !governedWorkActive && (canDeleteValue === undefined ? canManage && editable : Boolean(canDeleteValue));
              const deleteBlockReason = text(campaign, 'DeleteBlockReason', 'deleteBlockReason') || 'La campaña no puede eliminarse en su estado actual.';
              const currentRunNumber = text(campaign, 'CurrentResultRunNumber', 'currentResultRunNumber');
              const currentDeviationCount = number(campaign, 'CurrentDeviationCount', 'currentDeviationCount');

              return (
                <tr key={id || text(campaign, 'Code', 'code')}>
                  <td className="wideCampaignColumn">
                    <strong>{text(campaign, 'Name', 'name') || 'Campaña'}</strong>
                    <small>{text(campaign, 'ScopeName', 'scopeName')}</small>
                    {recurring && <small>{scheduleDescription}</small>}
                  </td>
                  <td>{scopeLabel(text(campaign, 'ScopeType', 'scopeType'))}</td>
                  <td>{text(campaign, 'CreatedByName', 'createdByName', 'CreatedBy', 'createdBy') || 'SATAxis'}</td>
                  <td><span className="stateChip neutral">{statusLabel(campaign)}</span>{pendingOperations.length > 0 ? <GovernedOperationStatusCell operations={pendingOperations} /> : deletionPending && <small>Eliminación pendiente</small>}</td>
                  <td>{dateTime(text(campaign, 'startDate'), displayTimeZone)}</td>
                  <td>{dateTime(text(campaign, 'endDate'), displayTimeZone)}</td>
                  <td>{dateTime(text(campaign, 'nextOccurrenceAt'), displayTimeZone)}</td>
                  <td>{dateTime(text(campaign, 'LastRunAt', 'lastRunAt'), displayTimeZone)}</td>
                  <td>{number(campaign, 'TotalItems', 'totalItems')}</td>
                  <td>{number(campaign, 'LastRunDeviationCount', 'lastRunDeviationCount')}</td>
                  <td>{currentRunNumber ? <><strong>{currentDeviationCount.toLocaleString('es-AR')}</strong><small>{currentRunNumber}</small></> : 'Sin resultado vigente'}</td>
                  <td>
                    <div className="campaign103Actions">
                      {editable && id ? <Link className="ghostButton compactButton" {...certificationCampaignEditorNavigation(id, 'edit')}>Editar</Link> : <button type="button" className="ghostButton compactButton" disabled title={editBlockReason}>Editar</button>}
                      {!editable && canManage && id && <Link className="ghostButton compactButton" {...certificationCampaignEditorNavigation(id, 'clone')}>Nueva versión</Link>}
                      {recurring ? (
                        <>
                          {!recurrenceStatus && editable && <button type="button" className="ghostButton compactButton" onClick={() => void scheduleDraftRecurrence(campaign)} disabled={changing || !canManage} title={canManage ? undefined : manageBlockReason}>{changing ? 'Procesando...' : 'Activar recurrencia'}</button>}
                          {recurrenceControllable && <button type="button" className="ghostButton compactButton" onClick={() => void requestReprogramRecurrence(campaign)} disabled={changing || !canManage} title={canManage ? undefined : manageBlockReason}>{changing ? 'Procesando...' : 'Reprogramar recurrencia'}</button>}
                          {recurrenceControllable && <button type="button" className="ghostButton compactButton" onClick={() => void requestRecurrenceControl(campaign, recurrencePaused ? 'resume' : 'pause')} disabled={changing || !canManage} title={canManage ? undefined : manageBlockReason}>{recurrencePaused ? 'Reanudar recurrencia' : 'Pausar recurrencia'}</button>}
                          {recurrenceControllable && <button type="button" className="ghostButton compactButton" onClick={() => void requestRecurrenceControl(campaign, 'cancel')} disabled={changing || !canManage} title={canManage ? undefined : manageBlockReason}>Cancelar recurrencia</button>}
                        </>
                      ) : scheduled ? (
                        <>
                          <button type="button" className="ghostButton compactButton" onClick={() => void requestReprogram(campaign)} disabled={changing || !canManage} title={canManage ? undefined : manageBlockReason}>{changing ? 'Procesando...' : 'Reprogramar'}</button>
                          <button type="button" className="ghostButton compactButton" onClick={() => void requestCancel(campaign)} disabled={changing || !canManage} title={canManage ? undefined : manageBlockReason}>Cancelar programación</button>
                        </>
                      ) : (
                        <button type="button" className="ghostButton compactButton" onClick={() => void requestSchedule(campaign)} disabled={changing || !canManage || !editable} title={!canManage ? manageBlockReason : !editable ? editBlockReason : undefined}>{changing ? 'Procesando...' : 'Programar'}</button>
                      )}
                      {(rawStatus === 'draft' || rawStatus === 'borrador') && <button type="button" className="ghostButton compactButton dangerButton" onClick={() => void requestDelete(campaign)} disabled={changing || governedWorkActive || !canDelete} title={governedWorkActive ? 'La campaña ya tiene un cambio gobernado pendiente.' : canDelete ? undefined : deleteBlockReason}>Eliminar</button>}
                      <button type="button" className="compactButton" onClick={() => void executeCampaign(campaign)} disabled={runningId === id || changing || governedWorkActive}>{runningId === id ? 'Ejecutando...' : 'Ejecutar'}</button>
                    </div>
                  </td>
                </tr>
              );
            })}
            {!loading && campaigns.length === 0 && <tr><td colSpan={12} className="emptyCell">No hay campañas configuradas.</td></tr>}
          </tbody>
        </table>
      </div>
      <Pagination page={page} pageSize={pageSize} total={campaigns.length} loading={loading} itemLabel="campañas"
        onPageChange={(next, size) => { setPage(next); setPageSize(size); }} />
    </section>
  );
}
