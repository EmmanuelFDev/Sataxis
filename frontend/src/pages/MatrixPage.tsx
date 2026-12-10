import { useGrantedResourcePermissions } from '@/features/auth/AuthContext';
// LEGACY: esta pantalla no tiene importadores ni una ruta activa. Se conserva hasta decidir su eliminación definitiva.
import { Fragment, FormEvent, useMemo, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api, getApiBaseUrl, getToken, PagedResult } from '../services/api';
import { valueTranslations } from '../features/admin/resourceConfigs';
import { updateSecurityMatrix } from '../features/security-matrices/api/securityMatrixUpdate';
import { sataxisConfirm } from '../features/dialogs/SataxisDialogs';
import type { EntityId } from '@/shared/entityId';
import { normalizeSearchText } from '@/shared/utils/textSearch';

type AnyRecord = Record<string, unknown> & { id?: EntityId };
type Matrix = AnyRecord & { id: EntityId; matrixGroupId: EntityId; matrixGroupCode: string; code: string; name: string; status: string; isBaseline: boolean; currentVersionId?: EntityId; publishedVersionId?: EntityId; deletionPending?: boolean; deletionTaskId?: EntityId };
type MatrixVersion = AnyRecord & { id: EntityId; securityMatrixId: EntityId; versionNumber: number; status: string; rowCount?: number; publishedAt?: string; approvedAt?: string; submittedAt?: string; changeSummary?: string };
type Campaign = AnyRecord & { id: EntityId; name?: string; status?: string; scopeJson?: string };

const matrixTypes = [
  ['ByUser', 'Por usuario'], ['ByPerson', 'Por identidad'], ['ByAccount', 'Por cuenta'], ['ByRole', 'Por rol'], ['ByPermission', 'Por permiso'], ['ByApplication', 'Por aplicación'], ['BySystem', 'Por plataforma técnica'], ['ByOrganizationUnit', 'Por unidad organizativa'], ['ByPosition', 'Por posición laboral'], ['CriticalPermissions', 'Permisos críticos'], ['SoD', 'Segregación de funciones']
];

const runningCampaignStatuses = new Set(['Running', 'Scheduled', 'Paused']);
const emptyForm = { matrixGroupId: '', matrixType: 'ByUser' };

const matrixWorkflowPermissions = {
  versions: 'CreateVersion',
  submitapproval: 'SubmitVersion',
  approve: 'DecideVersion',
  reject: 'DecideVersion',
  publish: 'PublishVersion',
} as const;

type MatrixWorkflowAction = keyof typeof matrixWorkflowPermissions;

export function MatrixPage() {
  const grants = useGrantedResourcePermissions();
  return grants?.includes('SecurityMatrix.Read') ? <AuthorizedMatrixPage /> : (
    <p className="p-4 text-secondary-color">No tenés permiso para consultar matrices.</p>
  );
}

function AuthorizedMatrixPage() {
  const grants = useGrantedResourcePermissions() ?? [];
  const canCreate = grants.includes('SecurityMatrix.Create') && grants.includes('MatrixGroup.Read');
  const canEdit = grants.includes('SecurityMatrix.UpdateAttributes');
  const canDelete = grants.includes('SecurityMatrix.Delete');
  const canExportCsv = grants.includes('SecurityMatrix.ExportCsv');
  const canDownloadOriginal = grants.includes('SecurityMatrix.DownloadOriginal');
  const canRunWorkflow = (action: MatrixWorkflowAction) =>
    grants.includes('SecurityMatrix.' + matrixWorkflowPermissions[action]);
  const queryClient = useQueryClient();
  const { data, isLoading } = useQuery({ queryKey: ['security-matrices'], queryFn: ({ signal }) => api.list<Matrix>('securitymatrices', 1, 500, undefined, undefined, signal) });
  const { data: versionsResult } = useQuery({ queryKey: ['security-matrix-versions'], queryFn: ({ signal }) => api.list<MatrixVersion>('securitymatrixversions', 1, 1000, undefined, undefined, signal) });
  const { data: campaignsResult } = useQuery({
    queryKey: ['certification-campaigns-for-matrix-lock'],
    enabled: grants.includes('CertificationCampaign.Read'),
    queryFn: async ({ signal }) => {
      const response = await api.raw<Campaign[] | { items?: Campaign[] }>('/api/certificationworkbench/campaigns', { signal: signal });
      return Array.isArray(response) ? response : response.items ?? [];
    },
  });
  const { data: matrixGroupsResult } = useQuery({ queryKey: ['matrix-groups-for-matrices'], enabled: grants.includes('MatrixGroup.Read'), queryFn: ({ signal }) => api.list<AnyRecord>('matrixgroups', 1, 500, undefined, undefined, signal) });
  const { data: lookups } = useQuery({
    queryKey: ['matrix-lookups', grants.includes('TechnicalPlatform.Read'), grants.includes('BusinessApplication.Read'),
      grants.includes('OrganizationUnit.Read'), grants.includes('Person.Read')],
    queryFn: async ({ signal }) => {
      const [technicalPlatforms, applications, organizationUnits, persons] = await Promise.all([
        grants.includes('TechnicalPlatform.Read') ? api.list<AnyRecord>('technicalplatforms', 1, 500, undefined, undefined, signal) : undefined,
        grants.includes('BusinessApplication.Read') ? api.list<AnyRecord>('applications', 1, 500, undefined, undefined, signal) : undefined,
        grants.includes('OrganizationUnit.Read') ? api.list<AnyRecord>('organizationunits', 1, 500, undefined, undefined, signal) : undefined,
        grants.includes('Person.Read') ? api.list<AnyRecord>('persons', 1, 200, undefined, undefined, signal) : undefined
      ]);
      return { technicalPlatforms, applications, organizationUnits, persons };
    }
  });

  const [form, setForm] = useState<Record<string, unknown>>(emptyForm);
  const [editing, setEditing] = useState<Matrix | null>(null);
  const [showForm, setShowForm] = useState(false);
  const [expandedMatrix, setExpandedMatrix] = useState<string | null>(null);
  const [search, setSearch] = useState('');
  const [statusFilter, setStatusFilter] = useState<'active' | 'drafts' | 'all'>('active');
  const [groupFilter, setGroupFilter] = useState('Todos');
  const [error, setError] = useState<string | null>(null);

  const lookupMaps = useMemo(() => ({
    technicalPlatforms: toMap(lookups?.technicalPlatforms),
    applications: toMap(lookups?.applications),
    organizationUnits: toMap(lookups?.organizationUnits)
  }), [lookups]);

  const matrixGroupOptions = useMemo(() => {
    const configured = (matrixGroupsResult?.items ?? [])
      .filter(group => group.isActive !== false)
      .sort((a, b) => Number(a.sortOrder ?? 0) - Number(b.sortOrder ?? 0) || String(a.name ?? a.code).localeCompare(String(b.name ?? b.code)))
      .map(group => ({ value: String(group.id ?? ''), label: String(group.name ?? group.code ?? '') }))
      .filter(group => group.value);
    return configured;
  }, [matrixGroupsResult?.items]);

  const matrixGroupLabelMap = useMemo(() => new Map(matrixGroupOptions.map(group => [group.value, group.label])), [matrixGroupOptions]);

  const versionsByMatrix = useMemo(() => {
    const map = new Map<string, MatrixVersion[]>();
    for (const version of versionsResult?.items ?? []) {
      const key = String(version.securityMatrixId ?? '');
      if (!map.has(key)) map.set(key, []);
      map.get(key)!.push(version);
    }
    for (const items of map.values()) items.sort((a, b) => Number(b.versionNumber ?? 0) - Number(a.versionNumber ?? 0));
    return map;
  }, [versionsResult?.items]);

  const campaigns = campaignsResult ?? [];
  const matricesFiltradas = useMemo(() => {
    const q = normalizeSearchText(search);
    return (data?.items ?? []).filter(matrix => {
      if (statusFilter === 'active' && !matrix.isBaseline && matrix.status !== 'Published') return false;
      if (statusFilter === 'drafts' && ['Published', 'Archived', 'Obsolete'].includes(String(matrix.status))) return false;
      if (groupFilter !== 'Todos' && String(matrix.matrixGroupId) !== groupFilter) return false;
      if (!q) return true;
      return normalizeSearchText(`${matrix.matrixGroupCode} ${matrix.code} ${matrix.name} ${translate(matrix.matrixType)} ${translate(matrix.status)}`).includes(q);
    }).sort((a, b) => a.matrixGroupCode.localeCompare(b.matrixGroupCode) || Number(b.isBaseline) - Number(a.isBaseline) || String(a.name).localeCompare(String(b.name)));
  }, [data?.items, search, statusFilter, groupFilter]);

  const groupedMatrices = useMemo(() => {
    const groups = new Map<string, Matrix[]>();
    for (const matrix of matricesFiltradas) {
      const group = String(matrix.matrixGroupId);
      if (!groups.has(group)) groups.set(group, []);
      groups.get(group)!.push(matrix);
    }
    return Array.from(groups.entries());
  }, [matricesFiltradas]);

  const saveMutation = useMutation({
    mutationFn: () => {
      const payload = sanitize({ ...form, code: form.code || generateCode(String(form.name ?? 'MATRIZ')) });
      if (editing?.id) return updateSecurityMatrix(editing, payload);
      return api.create<Matrix>('securitymatrices', payload);
    },
    onSuccess: async () => { closeForm(); await refreshAll(); },
    onError: err => setError(err instanceof Error ? err.message : 'Error al guardar la matriz')
  });

  const deleteMutation = useMutation({
    mutationFn: (id: EntityId) => api.remove('securitymatrices', id),
    onSuccess: refreshAll,
    onError: err => setError(err instanceof Error ? err.message : 'Error al eliminar la matriz')
  });

  const workflowMutation = useMutation({
    mutationFn: ({ id, action }: { id: EntityId; action: string }) => {
      if (action === 'versions') return api.post(`/api/securitymatrices/${id}/versions`, { changeSummary: 'Nueva versión generada desde la pantalla de matrices' });
      if (action === 'approve') return api.post(`/api/securitymatrices/${id}/approve`, { comment: 'Matriz aprobada desde SATAxis' });
      if (action === 'reject') return api.post(`/api/securitymatrices/${id}/reject`, { comment: 'Matriz rechazada desde SATAxis' });
      return api.post(`/api/securitymatrices/${id}/${action}`);
    },
    onSuccess: refreshAll,
    onError: err => setError(err instanceof Error ? err.message : 'Error al ejecutar la acción')
  });

  async function refreshAll() {
    setError(null);
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: ['security-matrices'] }),
      queryClient.invalidateQueries({ queryKey: ['security-matrix-versions'] }),
      queryClient.invalidateQueries({ queryKey: ['certification-campaigns-for-matrix-lock'] }),
    ]);
  }

  function submit(event: FormEvent) {
    event.preventDefault();
    if (editing ? !canEdit : !canCreate) return;
    setError(null);
    saveMutation.mutate();
  }

  function openCreate() {
    setEditing(null);
    setForm(emptyForm);
    setShowForm(true);
    setError(null);
  }

  function openEdit(matrix: Matrix) {
    setEditing(matrix);
    setForm(matrix);
    setShowForm(true);
    setError(null);
  }

  function closeForm() {
    setShowForm(false);
    setEditing(null);
    setForm(emptyForm);
  }

  function lockInfo(matrix: Matrix) {
    const lockedBy = campaigns.find(campaign => runningCampaignStatuses.has(String(campaign.status)) && String(campaign.scopeJson ?? '').includes(matrix.id));
    return lockedBy ? `Bloqueada por campaña en curso: ${lockedBy.name ?? lockedBy.id}` : '';
  }

  async function downloadMatrixFile(matrix: Matrix, kind: 'csv' | 'original') {
    setError(null);
    try {
      const token = getToken();
      const path = kind === 'csv' ? `/api/securitymatrices/${matrix.id}/exportcsv` : `/api/securitymatrices/${matrix.id}/downloadoriginal`;
      const apiBaseUrl = await getApiBaseUrl();
      const response = await fetch(`${apiBaseUrl}${path}`, { headers: token ? { Authorization: `Bearer ${token}` } : {} });
      if (!response.ok) {
        let message = `No se pudo descargar la matriz (${response.status}).`;
        try {
          const payload = await response.json();
          message = String(payload.message ?? payload.error ?? message);
        } catch { /* ignore */ }
        throw new Error(message);
      }
      const blob = await response.blob();
      const disposition = response.headers.get('content-disposition') ?? '';
      const match = /filename\*?=(?:UTF-8'')?"?([^";]+)"?/i.exec(disposition);
      const filename = decodeURIComponent(match?.[1] ?? `${matrix.code}.${kind === 'csv' ? 'csv' : 'xlsx'}`);
      const url = URL.createObjectURL(blob);
      const link = document.createElement('a');
      link.href = url;
      link.download = filename;
      document.body.appendChild(link);
      link.click();
      link.remove();
      URL.revokeObjectURL(url);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'No se pudo descargar la matriz.');
    }
  }

  return (
    <div className="matrixGovernancePage">
      <div className="pageHeader heroHeader certificationHeader matrixPageHeader">
        <div>
          <span className="eyebrow">Carga Matrices</span>
          <h1><span className="pageIcon">📐</span>Matrices de acceso</h1>
          <p>Las matrices de acceso permiten carga, edición, exportación, versionado y evidencia. Al confirmarlas actualizan el catálogo vigente de SATAxis; la certificación productiva compara la matriz vigente contra plataformas reales mediante conectores.</p>
        </div>
        {canCreate && <div className="headerActions"><button className="primaryActionButton" onClick={openCreate}>＋ Crear matriz</button></div>}
      </div>

      {error && <div className="alert error">{error}</div>}

      <section className="card tableCard enterpriseTableCard matrixListCard">
        <div className="tableToolbar resourceToolbar matrixToolbar">
          <div>
            <span className="eyebrow subtleEyebrow">Evidencia de matrices cargadas</span>
            <h2>Listado de matrices</h2>
            <p>Seleccioná una matriz para ver versiones, aprobar/publicar, descargar el archivo original o exportar una versión en CSV editable para corregir fuera y volver a cargar.</p>
          </div>
          <div className="resourceToolbarControls">
            <div className="segmentedTabs">
              <button type="button" className={statusFilter === 'active' ? 'selected' : ''} onClick={() => setStatusFilter('active')}>Activas</button>
              <button type="button" className={statusFilter === 'drafts' ? 'selected' : ''} onClick={() => setStatusFilter('drafts')}>En gestión</button>
              <button type="button" className={statusFilter === 'all' ? 'selected' : ''} onClick={() => setStatusFilter('all')}>Todas</button>
            </div>
            <label className="compactFilter"><span>Grupo</span><select value={groupFilter} onChange={event => setGroupFilter(event.target.value)}><option>Todos</option>{matrixGroupOptions.map(group => <option key={group.value} value={group.value}>{group.label}</option>)}</select></label><div className="searchBox"><input value={search} onChange={event => setSearch(event.target.value)} placeholder="Buscar matriz..." /></div>
            <button type="button" className="ghostButton compactButton" onClick={refreshAll} title="Actualizar">↻</button>
          </div>
        </div>

        {isLoading ? <p>Cargando matrices...</p> : <div className="tableScroll matrixTableScroll"><table className="matrixMasterTable">
          <thead><tr><th></th><th>Grupo</th><th>ID interno</th><th>Nombre</th><th>Tipo</th><th>Alcance</th><th>Estado</th><th>Versión activa</th><th>Versiones</th><th>Acciones</th></tr></thead>
          <tbody>
            {matricesFiltradas.length === 0 && <tr><td colSpan={10} className="emptyCell">No hay matrices para mostrar.</td></tr>}
            {groupedMatrices.map(([group, items]) => <Fragment key={group}>
              <tr className="matrixGroupHeader"><td colSpan={10}><strong>{matrixGroupLabelMap.get(group) ?? group}</strong><span>{items.length} matrices</span></td></tr>
              {items.map(matrix => {
                const versions = versionsByMatrix.get(matrix.id) ?? [];
                const publishedVersion = versions.find(version => version.id === matrix.publishedVersionId) ?? versions.find(version => version.status === 'Published');
                const locked = lockInfo(matrix);
                const isExpanded = expandedMatrix === matrix.id;
                return <FragmentRow key={matrix.id} matrix={matrix} versions={versions} publishedVersion={publishedVersion} isExpanded={isExpanded} locked={locked} lookupMaps={lookupMaps} onToggle={() => setExpandedMatrix(isExpanded ? null : matrix.id)} onEdit={canEdit ? () => openEdit(matrix) : undefined} onDelete={canDelete ? () => { if (locked || matrix.deletionPending) return; void sataxisConfirm('¿Eliminar esta matriz?', { title: 'Eliminar matriz', confirmLabel: 'Eliminar', tone: 'danger' }).then(ok => { if (ok) deleteMutation.mutate(matrix.id); }); } : undefined} onExportCsv={canExportCsv ? () => downloadMatrixFile(matrix, 'csv') : undefined} onDownloadOriginal={canDownloadOriginal ? () => downloadMatrixFile(matrix, 'original') : undefined} canRunWorkflow={canRunWorkflow} onWorkflow={action => { if (canRunWorkflow(action)) workflowMutation.mutate({ id: matrix.id, action }); }} pending={Boolean(matrix.deletionPending) || workflowMutation.isPending || deleteMutation.isPending} />;
              })}
            </Fragment>)}
          </tbody>
        </table></div>}
      </section>

      {showForm && (editing ? canEdit : canCreate) && <div className="modalBackdrop" role="dialog" aria-modal="true">
        <form className="modalPanel enterpriseModalForm enterpriseForm matrixModal" onSubmit={submit}>
          <div className="modalHeader">
            <div>
              <span className="eyebrow subtleEyebrow">{editing ? 'Edición controlada' : 'Alta controlada'}</span>
              <h2>{editing ? 'Editar matriz' : 'Nueva matriz'}</h2>
              <p>{editing ? 'Los cambios no deberían realizarse sobre matrices bloqueadas por campañas en curso.' : 'La nueva matriz inicia en borrador y luego puede enviarse al workflow de aprobación.'}</p>
            </div>
            <button type="button" className="iconButton ghostButton" onClick={closeForm} title="Cerrar" aria-label="Cerrar">×</button>
          </div>
          <div className="formGrid">
            <label className="field"><span>Grupo de matriz</span><select disabled={Boolean(editing)} value={String(form.matrixGroupId ?? '')} onChange={e => setForm({ ...form, matrixGroupId: e.target.value })} required><option value="">Seleccionar grupo</option>{matrixGroupOptions.map(group => <option key={group.value} value={group.value}>{group.label}</option>)}</select><small>El Grupo se define al crear la Matriz y no cambia en la edición de ficha.</small></label><label className="field"><span>Identificador interno</span><input value={String(form.code ?? '')} onChange={e => setForm({ ...form, code: e.target.value })} placeholder="Se genera automáticamente si lo dejás vacío" /></label>
            <label className="field"><span>Nombre *</span><input value={String(form.name ?? '')} onChange={e => setForm({ ...form, name: e.target.value })} required /></label>
            <label className="field wideField"><span>Descripción</span><textarea value={String(form.description ?? '')} onChange={e => setForm({ ...form, description: e.target.value })} /></label>
            <label className="field"><span>Tipo de matriz</span><select value={String(form.matrixType ?? 'ByUser')} onChange={e => setForm({ ...form, matrixType: e.target.value })}>{matrixTypes.map(([value, label]) => <option key={value} value={value}>{label}</option>)}</select></label>
            <LookupSelect label="Plataforma Técnica" value={form.technicalPlatformId} items={lookups?.technicalPlatforms} onChange={value => setForm({ ...form, technicalPlatformId: value })} />
            <LookupSelect label="Aplicación" value={form.businessApplicationId} items={lookups?.applications} onChange={value => setForm({ ...form, businessApplicationId: value })} />
            <LookupSelect label="Unidad organizativa" value={form.organizationUnitId} items={lookups?.organizationUnits} onChange={value => setForm({ ...form, organizationUnitId: value })} />
            <LookupSelect label="Identidad responsable" value={form.ownerPersonId} items={lookups?.persons} onChange={value => setForm({ ...form, ownerPersonId: value })} />
            <label className="field wideField"><span>Notas</span><textarea value={String(form.notes ?? '')} onChange={e => setForm({ ...form, notes: e.target.value })} /></label>
          </div>
          <div className="formFooter"><button type="button" className="ghostButton" onClick={closeForm}>Cancelar</button><button disabled={saveMutation.isPending}>{saveMutation.isPending ? 'Guardando...' : 'Guardar matriz'}</button></div>
        </form>
      </div>}
    </div>
  );
}

function FragmentRow({ matrix, versions, publishedVersion, isExpanded, locked, lookupMaps, onToggle, onEdit, onDelete, onExportCsv, onDownloadOriginal, canRunWorkflow, onWorkflow, pending }: { matrix: Matrix; versions: MatrixVersion[]; publishedVersion?: MatrixVersion; isExpanded: boolean; locked: string; lookupMaps: ReturnType<typeof createLookupMaps>; onToggle: () => void; onEdit?: () => void; onDelete?: () => void; onExportCsv?: () => void; onDownloadOriginal?: () => void; canRunWorkflow: (action: MatrixWorkflowAction) => boolean; onWorkflow: (action: MatrixWorkflowAction) => void; pending: boolean }) {
  const canEdit = !locked && !matrix.deletionPending && !['Published'].includes(String(matrix.status));
  const canDelete = !locked && !matrix.deletionPending && !matrix.isBaseline && matrix.status !== 'PendingApproval';
  return <>
    <tr className={`matrixMasterRow ${isExpanded ? 'expanded' : ''}`}>
      <td><button type="button" className="rowExpandButton" onClick={onToggle} title="Ver versiones">{isExpanded ? '⌄' : '›'}</button></td>
      <td><span className="stateChip neutral">{matrix.matrixGroupCode}</span></td><td><strong>{matrix.code}</strong>{locked && <small className="tableSubtext warningText">{locked}</small>}</td>
      <td>{matrix.name}</td>
      <td>{translate(matrix.matrixType)}</td>
      <td>{scopeText(matrix, lookupMaps)}</td>
      <td><span className={`stateChip ${matrix.isBaseline ? 'yes' : 'status'}`}>{matrix.deletionPending ? 'Eliminación pendiente' : matrix.isBaseline ? 'Activa' : translate(matrix.status)}</span></td>
      <td>{publishedVersion ? `v${publishedVersion.versionNumber}` : '-'}</td>
      <td><span className="stateChip neutral">{versions.length}</span></td>
      <td className="actions iconActions matrixActions">
        {onEdit && <button type="button" className="iconButton ghostButton" onClick={onEdit} disabled={!canEdit} title={canEdit ? 'Editar matriz' : 'No se puede editar una matriz publicada o bloqueada'}>✎</button>}
        {onExportCsv && <button type="button" className="iconButton ghostButton" onClick={onExportCsv} title="Exportar versión CSV editable">CSV</button>}
        {onDownloadOriginal && <button type="button" className="iconButton ghostButton" onClick={onDownloadOriginal} title="Descargar archivo original importado">XLS</button>}
        {canRunWorkflow('versions') && <button type="button" className="iconButton ghostButton" onClick={() => onWorkflow('versions')} disabled={Boolean(locked) || pending} title="Crear nueva versión">＋</button>}
        {onDelete && <button type="button" className="iconButton danger" onClick={onDelete} disabled={!canDelete || pending} title={canDelete ? 'Eliminar matriz' : 'No se puede eliminar una matriz activa, pendiente de aprobación, bloqueada o con eliminación pendiente'}>🗑</button>}
      </td>
    </tr>
    {isExpanded && <tr className="matrixVersionsRow"><td colSpan={10}>
      <div className="matrixVersionsPanel">
        <div className="matrixVersionsHeader"><strong>Versiones de {matrix.name}</strong><small>Workflow: borrador → pendiente de aprobación → aprobada → publicada / activa.</small></div>
        {versions.length === 0 ? <div className="emptyEnterprise"><strong>Sin versiones</strong><span>Creá una nueva versión para cargar filas de matriz o importar datos desde archivo.</span></div> : <div className="versionList">
          {versions.map(version => <VersionCard key={version.id} version={version} active={version.id === matrix.publishedVersionId || version.status === 'Published'} locked={Boolean(locked)} pending={pending} canRunWorkflow={canRunWorkflow} onWorkflow={onWorkflow} />)}
        </div>}
      </div>
    </td></tr>}
  </>;
}

function VersionCard({ version, active, locked, pending, canRunWorkflow, onWorkflow }: { version: MatrixVersion; active: boolean; locked: boolean; pending: boolean; canRunWorkflow: (action: MatrixWorkflowAction) => boolean; onWorkflow: (action: MatrixWorkflowAction) => void }) {
  const status = String(version.status);
  const canSubmit = ['Draft', 'Loaded', 'Rejected'].includes(status) && !locked;
  const canApprove = status === 'PendingApproval' && !locked;
  const canPublish = status === 'Approved' && !locked;
  return <article className={`versionCard ${active ? 'activeVersion' : ''}`}>
    <div><strong>Versión {version.versionNumber}</strong><small>{version.changeSummary || 'Sin resumen de cambios'}</small></div>
    <span className={`stateChip ${active ? 'yes' : 'status'}`}>{active ? 'Activa' : translate(status)}</span>
    <span>{version.rowCount ?? 0} filas</span>
    <div className="versionActions">
      {canRunWorkflow('submitapproval') && <button type="button" className="workflowIconButton" disabled={!canSubmit || pending} onClick={() => onWorkflow('submitapproval')} title="Solicitar publicación según la política vigente">↗<span>Solicitar</span></button>}
      {canRunWorkflow('approve') && <button type="button" className="workflowIconButton" disabled={!canApprove || pending} onClick={() => onWorkflow('approve')} title="Aprobar">✓<span>Aprobar</span></button>}
      {canRunWorkflow('reject') && <button type="button" className="workflowIconButton" disabled={!canApprove || pending} onClick={() => onWorkflow('reject')} title="Rechazar">×<span>Rechazar</span></button>}
      {canRunWorkflow('publish') && <button type="button" className="workflowIconButton publish" disabled={!canPublish || pending} onClick={() => onWorkflow('publish')} title="Publicar como activa">●<span>Activar</span></button>}
    </div>
  </article>;
}

function LookupSelect({ label, value, items, onChange }: { label: string; value: unknown; items?: PagedResult<AnyRecord>; onChange: (value: string | null) => void }) {
  return <label className="field"><span>{label}</span><select value={String(value ?? '')} onChange={e => onChange(e.target.value || null)}><option value="">Seleccione {label.toLowerCase()}</option>{items?.items.map(item => <option key={item.id} value={String(item.id)}>{lookupLabel(item)}</option>)}</select></label>;
}

function sanitize(input: Record<string, unknown>) {
  return Object.fromEntries(Object.entries(input).filter(([key]) => !['id', 'matrixGroupCode', 'status', 'currentVersionId', 'publishedVersionId', 'isBaseline', 'deletionPending', 'deletionTaskId', 'isDeleted', 'createdAt', 'createdBy', 'updatedAt', 'updatedBy', 'deletedAt', 'deletedBy', 'rowVersion'].includes(key)).map(([key, value]) =>
    [key, value === '' && key !== 'description' && key !== 'notes' ? null : value]));
}

function createLookupMaps(lookups?: { technicalPlatforms?: PagedResult<AnyRecord>; applications?: PagedResult<AnyRecord>; organizationUnits?: PagedResult<AnyRecord> }) {
  return { technicalPlatforms: toMap(lookups?.technicalPlatforms), applications: toMap(lookups?.applications), organizationUnits: toMap(lookups?.organizationUnits) };
}

function toMap(result?: PagedResult<AnyRecord>) {
  return new Map((result?.items ?? []).map(item => [String(item.id), lookupLabel(item)]));
}

function lookupLabel(item: AnyRecord) {
  if (item.displayName) return String(item.displayName);
  if (item.firstName || item.lastName) return [item.firstName, item.lastName, item.employeeNumber ? `· ${item.employeeNumber}` : ''].filter(Boolean).join(' ');
  if (item.name && item.code) return `${item.name} · ${item.code}`;
  return String(item.name ?? item.code ?? item.email ?? item.id);
}

function scopeText(row: Matrix, lookupMaps: ReturnType<typeof createLookupMaps>) {
  const parts = [lookupMaps.technicalPlatforms.get(String(row.technicalPlatformId)), lookupMaps.applications.get(String(row.businessApplicationId)), lookupMaps.organizationUnits.get(String(row.organizationUnitId))].filter(Boolean);
  return parts.length ? parts.join(' / ') : 'General';
}

function generateCode(value: string) {
  return value.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toUpperCase().replace(/[^A-Z0-9]+/g, '-').replace(/^-|-$/g, '').slice(0, 42) || `MATRIZ-${Date.now()}`;
}

function translate(value: unknown) {
  const text = String(value ?? '');
  return valueTranslations[text] ?? text;
}
