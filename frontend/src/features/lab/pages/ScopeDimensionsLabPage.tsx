import { DeleteButton, EditButton } from '@/components/shared/actions/TableActions';
import { TableButtonDropdown } from '@/components/shared/tables/TableButtonDropdown';
import { UserCardIconBadge } from '@/components/svgIcon/svgIcon';
import { Button } from '@/components/ui/button';
import { DatePicker } from '@/components/ui/DatePicker';
import { Input } from '@/components/ui/input';
import { Label } from '@/components/ui/label';
import { Textarea } from '@/components/ui/textarea';
import { cn } from '@/lib/utils';
import { RefreshButton } from '@/shared/ui/Buttons/RefreshButton';
import { KpiStatCard } from '@/shared/ui/Dashboard';
import { EntityScopePicker } from '@/shared/ui/DisjointScopePicker';
import { PillGroup } from '@/shared/ui/FilterBar/PillGroup';
import { FormLayout } from '@/shared/ui/FormLayout';
import { SearchInput } from '@/shared/ui/Inputs/ExpandableSearchInput';
import { MultiSelectCombobox, type MultiSelectOption } from '@/shared/ui/MultiSelectCombobox';
import { PageContainer } from '@/shared/ui/PageContainer/PageContainer';
import { PageHeader } from '@/shared/ui/PageHeader/PageHeader';
import { Pill } from '@/shared/ui/Pill/Pill';
import { SplitLayout } from '@/shared/ui/SplitLayout/SplitLayout';
import { useModalManager } from '@/shared/ui/SplitLayout/useModalManager';
import { Wizard, type StepItem, type WizardRef } from '@/shared/ui/Stepper';
import { Switch } from '@/shared/ui/Switch';
import type { EntityId } from '@/shared/entityId';
import { normalizeSearchText } from '@/shared/utils/textSearch';
import type { GridColDef } from '@mui/x-data-grid';
import {
  AlertCircle,
  AppWindow,
  ArrowDown,
  ArrowUp,
  Briefcase,
  Building2,
  Calendar,
  CheckCircle2,
  FileCheck,
  Key,
  Layers,
  Play,
  PlayCircle,
  Plus,
  Server,
  Shield,
  Sliders,
  Trash2,
  UserCheck,
  Users
} from 'lucide-react';
import React, { useEffect, useMemo, useRef, useState } from 'react';
import { useNavigate } from 'react-router-dom';

// Tipos de Dimensiones Soportadas
type OrgDimensionType = 'Company' | 'OrganizationUnit' | 'Position' | 'LaborRole' | 'Person';
type TechDimensionType = 'TechnicalPlatform' | 'Application' | 'TechnicalRole';

interface DimensionItemState {
  id: string;
  type: OrgDimensionType | TechDimensionType;
  title: string;
  description: string;
  icon: React.ReactNode;
  included: (string | number)[];
  excluded: (string | number)[];
  includeDescendants?: boolean;
}

interface AvailableDimensionDef {
  type: OrgDimensionType | TechDimensionType;
  title: string;
  desc: string;
  icon: React.ReactNode;
}

const AVAILABLE_ORG_DIMENSIONS: AvailableDimensionDef[] = [
  { type: 'Company', title: 'Empresas', desc: 'Filtra por entidades societarias', icon: <Building2 className="size-4" /> },
  { type: 'OrganizationUnit', title: 'Unidades Organizativas', desc: 'Áreas, gerencias y departamentos', icon: <Users className="size-4" /> },
  { type: 'Position', title: 'Puestos de Trabajo', desc: 'Posiciones y cargos en la estructura', icon: <Briefcase className="size-4" /> },
  { type: 'LaborRole', title: 'Roles Laborales', desc: 'Funciones y responsabilidades asignadas', icon: <Shield className="size-4" /> },
  { type: 'Person', title: 'Identidades', desc: 'Colaboradores puntuales por legajo', icon: <UserCheck className="size-4" /> },
];

const AVAILABLE_TECH_DIMENSIONS: AvailableDimensionDef[] = [
  { type: 'TechnicalPlatform', title: 'Plataformas', desc: 'Sistemas operativos y nubes', icon: <Server className="size-4" /> },
  { type: 'Application', title: 'Aplicaciones', desc: 'Sistemas de negocio y servicios', icon: <AppWindow className="size-4" /> },
  { type: 'TechnicalRole', title: 'Roles Técnicos', desc: 'Perfiles de acceso y permisos', icon: <Key className="size-4" /> },
];

const RESPONSIBLE_OPTIONS: MultiSelectOption[] = [
  { value: 'per_0025', label: 'Dimare, Mauro', description: 'mauro.dimare@sataxis.com · Auditor de Seguridad', group: 'Auditores' },
  { value: 'per_0110', label: 'Acosta, María', description: 'maria.acosta@sataxis.com · Líder Ciberseguridad', group: 'Ciberseguridad' },
  { value: 'per_0342', label: 'García, Juan', description: 'juan.garcia@sataxis.com · Gerente Operaciones', group: 'Operaciones' },
  { value: 'per_0891', label: 'Pérez, Gonzalo', description: 'gonzalo.perez@sataxis.com · Responsable IT', group: 'IT' },
];

// Fila de la grilla de Campañas del laboratorio
export interface CertificationCampaignRow {
  id: string;
  code: string;
  name: string;
  description?: string;
  status: 'Draft' | 'InProgress' | 'Completed';
  startDate?: string | null;
  dueDate: string;
  selectedResponsibleIds?: (string | number)[];
  executionMode?: 'RunNow' | 'Scheduled';
  requireFullDecision?: boolean;
  includeAllOrg?: boolean;
  includeAllTech?: boolean;
  orgDimensions?: DimensionItemState[];
  techDimensions?: DimensionItemState[];
}

const INITIAL_CAMPAIGNS: CertificationCampaignRow[] = [];

/**
 * Subcomponente reutilizable para la lista de dimensiones (DRY)
 */
interface DimensionSectionProps {
  title: string;
  description: string;
  icon: React.ReactNode;
  dimensions: DimensionItemState[];
  availableDimensions: AvailableDimensionDef[];
  onAdd: (type: string) => void;
  onRemove: (index: number) => void;
  onMove: (index: number, delta: number) => void;
  onIncludedChange: (index: number, values: (string | number)[]) => void;
  onExcludedChange: (index: number, values: (string | number)[]) => void;
  onDescendantsChange?: (index: number, value: boolean) => void;
  includeAllActive?: boolean;
  onIncludeAllActiveChange?: (checked: boolean) => void;
  includeAllLabel?: string;
  includeAllDescription?: string;
}

function DimensionSection({
  title,
  description,
  icon,
  dimensions,
  availableDimensions,
  onAdd,
  onRemove,
  onMove,
  onIncludedChange,
  onExcludedChange,
  onDescendantsChange,
  includeAllActive = false,
  onIncludeAllActiveChange,
  includeAllLabel,
  includeAllDescription,
}: DimensionSectionProps) {
  return (
    <div className="flex flex-col gap-3">
      <div className="flex flex-col gap-2">
        <div className="flex items-center gap-2">
          {icon}
          <h3 className="text-xs font-bold text-primary-color uppercase tracking-wider">
            {title}
          </h3>
        </div>

        <span className="text-[11px] text-secondary-color">
          {description}
        </span>

        {onIncludeAllActiveChange && (
          <div className="flex items-center justify-between p-2.5 rounded-lg border border-soft bg-zinc-50/60 /40">
            <label className="flex items-center gap-2.5 cursor-pointer text-xs font-semibold text-primary-color select-none">
              <input
                type="checkbox"
                checked={includeAllActive}
                onChange={(e) => onIncludeAllActiveChange(e.target.checked)}
                className="rounded border-zinc-300 dark:border-zinc-700 text-zinc-900 dark:text-zinc-100 focus:ring-0 size-4 cursor-pointer"
              />
              <div className="flex flex-col">
                <span>{includeAllLabel || 'Incluir toda la población activa'}</span>
                {includeAllDescription && (
                  <span className="text-[10px] font-normal text-secondary-color">{includeAllDescription}</span>
                )}
              </div>
            </label>
          </div>
        )}

        <div className="flex items-center gap-1.5 flex-wrap pt-0.5">
          <span className="text-[11px] font-medium text-secondary-color">
            {includeAllActive ? 'Agregar dimensión para excluir:' : 'Agregar dimensión:'}
          </span>
          {availableDimensions.map((dim) => {
            const alreadyAdded = dimensions.some((d) => d.type === dim.type);
            return (
              <button
                key={dim.type}
                type="button"
                disabled={alreadyAdded}
                onClick={() => onAdd(dim.type)}
                className="flex items-center gap-1 px-2 py-1 text-[11px] font-semibold rounded-md border border-soft hover:bg-[var(--background-muted)] disabled:opacity-40 disabled:cursor-not-allowed transition-colors cursor-pointer"
              >
                <Plus className="size-3" />
                <span>{dim.title}</span>
              </button>
            );
          })}
        </div>
      </div>

      {dimensions.length === 0 ? (
        <div className="p-4 rounded-xl border border-dashed border-soft bg-zinc-50/20 /20 text-center text-xs text-secondary-color">
          {includeAllActive
            ? 'Todo el universo activo está incluido. Puedes agregar dimensiones arriba únicamente si necesitas excluir elementos específicos.'
            : 'Sin dimensiones configuradas. Selecciona una dimensión arriba para agregarla a la intersección.'}
        </div>
      ) : (
        <div className="flex flex-col gap-3">
          {dimensions.map((dim, idx) => (
            <div
              key={dim.id}
              className="p-4 rounded-xl border border-soft bg-zinc-50/40 /40 flex flex-col gap-3.5 shadow-2xs"
            >
              <div className="flex items-center justify-between border-b border-soft pb-2.5">
                <div className="flex items-center gap-3">
                  <div className="size-6 rounded-full bg-zinc-900 text-white dark:bg-zinc-100 dark:text-zinc-900 flex items-center justify-center text-xs font-bold shrink-0">
                    <span className="inline-flex items-center justify-center leading-none text-center select-none translate-y-[0.5px] tabular-nums">
                      {idx + 1}
                    </span>
                  </div>
                  <div className="flex items-center gap-2">
                    {dim.icon}
                    <span className="text-xs font-bold text-primary-color">{dim.title}</span>
                    <span className="text-[11px] text-secondary-color">({dim.description})</span>
                  </div>
                </div>

                <div className="flex items-center gap-1">
                  <button
                    type="button"
                    disabled={idx === 0}
                    onClick={() => onMove(idx, -1)}
                    className="p-1 rounded text-secondary-color hover:text-primary-color border-none bg-transparent disabled:opacity-30 cursor-pointer"
                    title="Mover antes"
                  >
                    <ArrowUp className="size-3.5" />
                  </button>
                  <button
                    type="button"
                    disabled={idx === dimensions.length - 1}
                    onClick={() => onMove(idx, 1)}
                    className="p-1 rounded text-secondary-color hover:text-primary-color border-none bg-transparent disabled:opacity-30 cursor-pointer"
                    title="Mover después"
                  >
                    <ArrowDown className="size-3.5" />
                  </button>
                  <button
                    type="button"
                    onClick={() => onRemove(idx)}
                    className="p-1 rounded text-rose-500 hover:bg-rose-50 dark:hover:bg-rose-950/30 border-none bg-transparent cursor-pointer"
                    title="Quitar dimensión"
                  >
                    <Trash2 className="size-3.5" />
                  </button>
                </div>
              </div>

              <EntityScopePicker
                dimensionType={dim.type}
                included={dim.included as EntityId[]}
                onIncludedChange={(vals) => onIncludedChange(idx, vals)}
                excluded={dim.excluded as EntityId[]}
                onExcludedChange={(vals) => onExcludedChange(idx, vals)}
                hideInclusion={includeAllActive}
              />

              {!includeAllActive && dim.type === 'OrganizationUnit' && onDescendantsChange && (
                <div className="pt-1 border-t border-soft">
                  <Switch
                    size="sm"
                    checked={dim.includeDescendants ?? true}
                    onCheckedChange={(val) => onDescendantsChange(idx, val)}
                    label="Incluir Unidades Descendientes"
                    description="Aplica recursivamente a todas las dependencias jerárquicas"
                  />
                </div>
              )}
            </div>
          ))}
        </div>
      )}
    </div>
  );
}

/**
 * Estado unificado del Formulario de Campaña y Dimensiones de Alcance.
 */
export interface ScopeDimensionsFormState {
  campaignCode: string;
  campaignName: string;
  campaignDescription: string;
  selectedResponsibleIds: (string | number)[];
  dueDate: string;
  executionMode: 'RunNow' | 'Scheduled';
  requireFullDecision: boolean;
  includeAllOrg: boolean;
  includeAllTech: boolean;
  orgDimensions: DimensionItemState[];
  techDimensions: DimensionItemState[];
}

export function formatDateForInput(dateStr?: string | null): string {
  if (!dateStr) return new Date().toISOString().slice(0, 10);
  if (dateStr.includes('/')) {
    const parts = dateStr.split('/');
    if (parts.length === 3) {
      const day = parts[0].padStart(2, '0');
      const month = parts[1].padStart(2, '0');
      const year = parts[2];
      return `${year}-${month}-${day}`;
    }
  }
  return dateStr;
}

export const EMPTY_SCOPE_FORM: ScopeDimensionsFormState = {
  campaignCode: '',
  campaignName: '',
  campaignDescription: '',
  selectedResponsibleIds: [],
  dueDate: '2026-09-16',
  executionMode: 'RunNow',
  requireFullDecision: true,
  includeAllOrg: false,
  includeAllTech: false,
  orgDimensions: [],
  techDimensions: [],
};

export function getInitialFormState(initialData?: CertificationCampaignRow | null): ScopeDimensionsFormState {
  if (!initialData) {
    const today = new Date().toISOString().slice(0, 10);
    return {
      ...EMPTY_SCOPE_FORM,
      campaignCode: `CRT-${new Date().toISOString().slice(0, 10).replace(/-/g, '')}-001`,
      dueDate: today,
    };
  }

  return {
    campaignCode: initialData.code ?? '',
    campaignName: initialData.name ?? '',
    campaignDescription: initialData.description ?? '',
    selectedResponsibleIds: initialData.selectedResponsibleIds ?? [],
    dueDate: formatDateForInput(initialData.dueDate),
    executionMode: initialData.executionMode ?? 'RunNow',
    requireFullDecision: initialData.requireFullDecision ?? true,
    includeAllOrg: initialData.includeAllOrg ?? false,
    includeAllTech: initialData.includeAllTech ?? false,
    orgDimensions: initialData.orgDimensions ?? [],
    techDimensions: initialData.techDimensions ?? [],
  };
}

interface ModeOptionCardProps {
  icon: React.ReactNode;
  title: string;
  description: string;
  selected: boolean;
  onClick: () => void;
  variant?: 'black' | 'gray';
}

function ModeOptionCard({
  icon,
  title,
  description,
  selected,
  onClick,
  variant = 'black',
}: ModeOptionCardProps) {
  const isBlack = variant === 'black';

  return (
    <button
      type="button"
      onClick={onClick}
      className={cn(
        'p-2.5 rounded-lg border text-left flex flex-col gap-1 transition-all cursor-pointer w-full',
        selected
          ? isBlack
            ? 'bg-zinc-900 text-white border-zinc-900 dark:bg-zinc-100 dark:text-zinc-900 dark:border-zinc-100 shadow-xs'
            : 'bg-zinc-100 text-primary-color border-zinc-300  dark:text-zinc-100 dark:border-zinc-700 shadow-xs'
          : 'border-soft bg-white  hover:bg-zinc-50/50 text-primary-color'
      )}
    >
      <div className="flex items-center gap-1.5 font-bold text-xs">
        {icon}
        <span>{title}</span>
      </div>
      <span
        className={cn(
          'text-[10px]',
          selected && isBlack
            ? 'text-zinc-300 dark:text-zinc-600'
            : 'text-secondary-color'
        )}
      >
        {description}
      </span>
    </button>
  );
}

export interface ScopeDimensionsFormProps {
  initialData?: CertificationCampaignRow | null;
  viewMode?: 'horizontal' | 'timeline';
  onComplete?: () => void;
}

export function ScopeDimensionsForm({
  initialData,
  viewMode = 'horizontal',
  onComplete,
}: ScopeDimensionsFormProps) {
  const wizardRef = useRef<WizardRef>(null);

  // Estado Unificado: vacío por defecto en alta y poblado si viene por props
  const [formData, setFormData] = useState<ScopeDimensionsFormState>(() =>
    getInitialFormState(initialData)
  );
  const [isSaved, setIsSaved] = useState<boolean>(Boolean(initialData));
  const [hasUnsavedChanges, setHasUnsavedChanges] = useState<boolean>(!initialData);

  useEffect(() => {
    setFormData(getInitialFormState(initialData));
    setIsSaved(Boolean(initialData));
    setHasUnsavedChanges(!initialData);
  }, [initialData]);

  const updateForm = <K extends keyof ScopeDimensionsFormState>(
    field: K,
    value: ScopeDimensionsFormState[K]
  ) => {
    setFormData((prev) => ({ ...prev, [field]: value }));
    setHasUnsavedChanges(true);
  };

  const isReady = !hasUnsavedChanges && (Boolean(initialData) || isSaved);

  // Funciones de manipulación de dimensiones
  const handleAddOrgDimension = (type: string) => {
    const meta = AVAILABLE_ORG_DIMENSIONS.find((d) => d.type === type);
    if (!meta) return;
    setFormData((prev) => ({
      ...prev,
      orgDimensions: [
        ...prev.orgDimensions,
        {
          id: `org-${Date.now()}`,
          type: meta.type as OrgDimensionType,
          title: meta.title,
          description: meta.desc,
          icon: meta.icon,
          included: [],
          excluded: [],
          includeDescendants: meta.type === 'OrganizationUnit',
        }
      ]
    }));
    setHasUnsavedChanges(true);
  };

  const handleAddTechDimension = (type: string) => {
    const meta = AVAILABLE_TECH_DIMENSIONS.find((d) => d.type === type);
    if (!meta) return;
    setFormData((prev) => ({
      ...prev,
      techDimensions: [
        ...prev.techDimensions,
        {
          id: `tech-${Date.now()}`,
          type: meta.type as TechDimensionType,
          title: meta.title,
          description: meta.desc,
          icon: meta.icon,
          included: [],
          excluded: [],
        }
      ]
    }));
    setHasUnsavedChanges(true);
  };

  const handleMoveDimension = (isOrg: boolean, index: number, delta: number) => {
    setFormData((prev) => {
      const key = isOrg ? 'orgDimensions' : 'techDimensions';
      const list = [...prev[key]];
      const target = index + delta;
      if (target < 0 || target >= list.length) return prev;
      const temp = list[index];
      list[index] = list[target];
      list[target] = temp;
      return { ...prev, [key]: list };
    });
    setHasUnsavedChanges(true);
  };

  const navigate = useNavigate();

  const handleSaveDraft = () => {
    setHasUnsavedChanges(false);
    setIsSaved(true);
  };

  const handleFinish = () => {
    handleSaveDraft();
    onComplete?.();
  };

  const handleSaveAsNew = () => {
    setFormData((prev) => ({
      ...prev,
      campaignCode: `CAMP-${Date.now().toString().slice(-4)}`,
      campaignName: `${prev.campaignName || 'Campaña'} (Copia)`,
    }));
    setHasUnsavedChanges(false);
    setIsSaved(true);
  };

  const handleResolveAndPreview = () => {
    navigate('/lab/dimensions/preview', {
      state: {
        breadcrumbItems: [
          { label: 'Laboratorio' },
          { label: 'Procesos de certificación', url: '/lab/dimensions' },
          { label: formData.campaignName || initialData?.name || 'Campaña', url: '/lab/dimensions' },
          { label: 'Vista previa de universo resuelto' },
        ],
        campaignName: formData.campaignName || initialData?.name || 'Campaña de certificación',
        scopeSummary: `Origen organizativo → alcance técnico · ${formData.includeAllOrg ? '3.250' : '53'} identidades · ${formData.includeAllTech ? 'Todo el catálogo activo' : '1 plataformas · 15 aplicaciones · 43 permisos'}`,
        includeAllOrg: formData.includeAllOrg,
        includeAllTech: formData.includeAllTech,
      },
    });
  };

  const wizardSteps: StepItem[] = [
    {
      id: 'basic-info',
      title: 'Datos Básicos',
      description: 'Identificación, propósito y responsables de la campaña',
      icon: <Sliders className="size-4" />,
      content: (
        <FormLayout>
          <FormLayout.Grid cols={2}>
            {/* Columna 1: Identificación y Responsable */}
            <div className="flex flex-col gap-4">
              <FormLayout.Item
                label="Nombre de la Campaña"
                required
                htmlFor="campaign-name"
              >
                <Input
                  id="campaign-name"
                  type="text"
                  value={formData.campaignName}
                  onChange={(e) => updateForm('campaignName', e.target.value)}
                  placeholder="Ej. Certificación Global Q3 2026"
                />

              </FormLayout.Item>

              <FormLayout.Item
                label="Identidad Responsable (Owner)"
                htmlFor="campaign-owner"
              >
                <MultiSelectCombobox
                  options={RESPONSIBLE_OPTIONS}
                  value={formData.selectedResponsibleIds}
                  onChange={(vals) => updateForm('selectedResponsibleIds', vals)}
                  placeholder="Seleccionar responsable único..."
                  searchPlaceholder="Buscar por nombre o legajo..."
                  enableModalPicker={true}
                  maxSelections={1}
                  modalTitle="Seleccionar Identidad Responsable"
                  modalDescription="Elige el auditor o líder responsable del seguimiento de esta campaña."
                  entityName="Responsables"
                />
              </FormLayout.Item>
            </div>

            {/* Columna 2: Descripción y Propósito */}
            <div className="flex flex-col gap-4">
              <FormLayout.Item
                label="Descripción / Propósito"
                htmlFor="campaign-description"
              >
                <Textarea
                  id="campaign-description"
                  rows={6}
                  value={formData.campaignDescription}
                  onChange={(e) => updateForm('campaignDescription', e.target.value)}
                  placeholder="Indique el motivo de la certificación, antecedentes y alcance general..."
                  className="min-h-[160px]"
                />
              </FormLayout.Item>
            </div>
          </FormLayout.Grid>
        </FormLayout>
      )
    },
    {
      id: 'dimensions',
      title: 'Dimensiones de Alcance',
      description: 'Cadena de intersección organizacional y técnica dinámica',
      icon: <Layers className="size-4" />,
      badge: (
        <Pill size="xs" variant="default">
          {formData.orgDimensions.length + formData.techDimensions.length} Dimensiones
        </Pill>
      ),
      content: (
        <div className="flex flex-col gap-6">
          <DimensionSection
            title="Origen"
            description="Empresas, áreas, puestos o identidades que participan en la evaluación."
            icon={<Building2 className="size-4 text-primary-color" />}
            includeAllActive={formData.includeAllOrg}
            onIncludeAllActiveChange={(val) => updateForm('includeAllOrg', val)}
            includeAllLabel="Incluir todas las Identidades activas"
            includeAllDescription="Evalúa toda la población activa del sistema sin requerir dimensiones de inclusión."
            dimensions={formData.orgDimensions}
            availableDimensions={AVAILABLE_ORG_DIMENSIONS}
            onAdd={handleAddOrgDimension}
            onRemove={(idx) => {
              setFormData((prev) => ({
                ...prev,
                orgDimensions: prev.orgDimensions.filter((_, i) => i !== idx),
              }));
              setHasUnsavedChanges(true);
            }}
            onMove={(idx, delta) => handleMoveDimension(true, idx, delta)}
            onIncludedChange={(idx, vals) => {
              setFormData((prev) => ({
                ...prev,
                orgDimensions: prev.orgDimensions.map((d, i) =>
                  i === idx ? { ...d, included: vals } : d
                ),
              }));
              setHasUnsavedChanges(true);
            }}
            onExcludedChange={(idx, vals) => {
              setFormData((prev) => ({
                ...prev,
                orgDimensions: prev.orgDimensions.map((d, i) =>
                  i === idx ? { ...d, excluded: vals } : d
                ),
              }));
              setHasUnsavedChanges(true);
            }}
            onDescendantsChange={(idx: number, val: boolean) => {
              setFormData((prev) => ({
                ...prev,
                orgDimensions: prev.orgDimensions.map((d, i) =>
                  i === idx ? { ...d, includeDescendants: val } : d
                ),
              }));
              setHasUnsavedChanges(true);
            }}
          />

          <DimensionSection
            title="Alcance Técnico"
            description="Plataformas, aplicaciones o roles técnicos cuyos accesos serán auditados."
            icon={<Server className="size-4 text-primary-color" />}
            includeAllActive={formData.includeAllTech}
            onIncludeAllActiveChange={(val) => updateForm('includeAllTech', val)}
            includeAllLabel="Incluir todo el Catálogo Técnico activo"
            includeAllDescription="Audita todas las plataformas, aplicaciones y permisos registrados en el catálogo."
            dimensions={formData.techDimensions}
            availableDimensions={AVAILABLE_TECH_DIMENSIONS}
            onAdd={handleAddTechDimension}
            onRemove={(idx) => {
              setFormData((prev) => ({
                ...prev,
                techDimensions: prev.techDimensions.filter((_, i) => i !== idx),
              }));
              setHasUnsavedChanges(true);
            }}
            onMove={(idx, delta) => handleMoveDimension(false, idx, delta)}
            onIncludedChange={(idx, vals) => {
              setFormData((prev) => ({
                ...prev,
                techDimensions: prev.techDimensions.map((d, i) =>
                  i === idx ? { ...d, included: vals } : d
                ),
              }));
              setHasUnsavedChanges(true);
            }}
            onExcludedChange={(idx, vals) => {
              setFormData((prev) => ({
                ...prev,
                techDimensions: prev.techDimensions.map((d, i) =>
                  i === idx ? { ...d, excluded: vals } : d
                ),
              }));
              setHasUnsavedChanges(true);
            }}
          />
        </div>
      )
    },
    {
      id: 'scheduling',
      title: 'Programación y Políticas',
      description: 'Fecha de ejecución, modo de lanzamiento y criterio de cierre',
      icon: <Calendar className="size-4" />,
      content: (
        <FormLayout>
          <FormLayout.Grid cols={2}>
            {/* Columna 1: Fecha de ejecución y Modo */}
            <div className="flex flex-col gap-4">
              <FormLayout.Item
                label="Fecha de ejecución"
                required
                htmlFor="campaign-due-date"
              >
                <DatePicker
                  value={formData.dueDate ? new Date(formData.dueDate.includes('T') ? formData.dueDate : `${formData.dueDate}T00:00:00`) : undefined}
                  onChange={(date) => {
                    if (date) {
                      const yyyy = date.getFullYear();
                      const mm = String(date.getMonth() + 1).padStart(2, '0');
                      const dd = String(date.getDate()).padStart(2, '0');
                      updateForm('dueDate', `${yyyy}-${mm}-${dd}`);
                    } else {
                      updateForm('dueDate', '');
                    }
                  }}
                  placeholder="Seleccionar fecha de ejecución..."
                  className="w-full"
                />
              </FormLayout.Item>

              <div className="flex flex-col gap-2">
                <Label className="text-sm font-semibold text-primary-color">Modo de Ejecución</Label>
                <div className="grid grid-cols-2 gap-2">
                  <ModeOptionCard
                    icon={<Play className="size-3 shrink-0" />}
                    title="Lanzar de Inmediato"
                    description="Genera las órdenes de certificación al confirmar el formulario"
                    selected={formData.executionMode === 'RunNow'}
                    variant="black"
                    onClick={() => {
                      const today = new Date().toISOString().slice(0, 10);
                      setFormData((prev) => ({
                        ...prev,
                        executionMode: 'RunNow',
                        dueDate: today,
                      }));
                      setHasUnsavedChanges(true);
                    }}
                  />

                  <ModeOptionCard
                    icon={<Calendar className="size-3 shrink-0" />}
                    title="Programada"
                    description="Queda en estado borrador hasta la fecha de apertura"
                    selected={formData.executionMode === 'Scheduled'}
                    variant="gray"
                    onClick={() => {
                      const scheduledDefault = '2026-09-19';
                      setFormData((prev) => ({
                        ...prev,
                        executionMode: 'Scheduled',
                        dueDate: prev.dueDate && prev.dueDate !== new Date().toISOString().slice(0, 10) ? prev.dueDate : scheduledDefault,
                      }));
                      setHasUnsavedChanges(true);
                    }}
                  />
                </div>
              </div>
            </div>

            {/* Columna 2: Criterio de Decisión de Cierre */}
            <div className="flex flex-col gap-4">
              <div className="p-4 rounded-xl border border-soft bg-zinc-50/40 /40 flex flex-col gap-3">
                <span className="text-xs font-bold text-primary-color">Criterio de Cierre y Cumplimiento</span>
                <Switch
                  size="sm"
                  checked={formData.requireFullDecision}
                  onCheckedChange={(val) => updateForm('requireFullDecision', val)}
                  label="Requerir Decisión Completa para Cierre"
                  description="Exigir decisión para todos los ítems evaluables antes del cierre"
                />
                <p className="text-[11px] text-secondary-color">
                  Esta política de auditoría exige que cada permiso alcanzado sea formalmente ratificado o revocado por el responsable antes de concluir el ciclo.
                </p>
              </div>
            </div>
          </FormLayout.Grid>
        </FormLayout>
      )
    },
    {
      id: 'confirmation',
      title: 'Confirmación y Universo',
      description: 'Cálculo de universo resuelto y despliegue',
      icon: <CheckCircle2 className="size-4" />,
      badge: isReady ? (
        <Pill size="xs" variant="emerald">Universo Resuelto</Pill>
      ) : (
        <Pill size="xs" variant="amber">Pendiente</Pill>
      ),
      content: (
        <div className="flex flex-col gap-5">
          {isReady ? (
            <>
              <div className="p-4 rounded-xl border border-emerald-200 dark:border-emerald-900 bg-emerald-50/40 dark:bg-emerald-950/20 flex items-start gap-3">
                <CheckCircle2 className="size-5 text-emerald-600  shrink-0 mt-0.5" />
                <div className="flex flex-col gap-1">
                  <span className="text-xs font-bold text-emerald-800 dark:text-emerald-300">
                    Campaña lista para ser lanzada
                  </span>
                  <p className="text-[11px] text-emerald-700 ">
                    Se notificará automáticamente a los responsables seleccionados ({formData.selectedResponsibleIds.length} asignados) y se crearán los ítems de revisión para cada líder de área.
                  </p>
                </div>
              </div>

              {/* Métricas del Universo Resuelto */}
              <div className="flex flex-col gap-2">
                <span className="text-xs font-bold text-primary-color">Universo Calculado de Evaluación</span>
                <span className="text-xs text-secondary-color">
                  Origen organizativo → alcance técnico · {formData.includeAllOrg ? '3.250' : '53'} identidades · {formData.includeAllTech ? 'Todo el catálogo activo' : '1 plataformas · 15 aplicaciones · 43 permisos'}
                </span>
              </div>

              <div className="grid grid-cols-2 lg:grid-cols-4 gap-3">
                <KpiStatCard
                  className="hover:bg-zinc-50/50 dark:hover:bg-zinc-800/30 border-soft bg-zinc-50/50"
                  title="Identidades"
                  value={formData.includeAllOrg ? "3,250" : "53"}
                  description={
                    <span>
                      {formData.includeAllOrg ? "Población activa total" : "Universo acotado por alcance"}
                    </span>
                  }
                />
                <KpiStatCard
                  className="hover:bg-zinc-50/50 dark:hover:bg-zinc-800/30 border-soft bg-zinc-50/50"
                  title="Cuentas"
                  value={formData.includeAllTech ? "9,600" : "53"}
                />
                <KpiStatCard
                  className="hover:bg-zinc-50/50 dark:hover:bg-zinc-800/30 border-soft bg-zinc-50/50"
                  title="Accesos"
                  value="51"
                  description={
                    <span>
                      Permisos y roles auditables
                    </span>
                  }
                />
                <KpiStatCard
                  className="hover:bg-zinc-50/50 dark:hover:bg-zinc-800/30 border-soft bg-zinc-50/50"
                  title="Conectores"
                  value="1"
                  description={
                    <span className="text-emerald-600  font-medium text-[11px]">
                      Fuentes de evidencia en línea
                    </span>
                  }
                />
              </div>
            </>
          ) : (
            <>
              <div className="p-4 rounded-xl border border-amber-200 dark:border-amber-900 bg-amber-50/40 dark:bg-amber-950/20 flex items-start gap-3">
                <AlertCircle className="size-5 text-amber-600 dark:text-amber-400 shrink-0 mt-0.5" />
                <div className="flex flex-col gap-1">
                  <span className="text-xs font-bold text-amber-800 dark:text-amber-300">
                    Guardá los cambios del borrador antes de lanzar o resolver
                  </span>
                  <p className="text-[11px] text-amber-700 dark:text-amber-400">
                    El universo consolidado de identidades, cuentas y accesos se encuentra vacío hasta que se guarden los cambios y se resuelva la campaña. Utilizá el botón "guardar cambios" para guardar y calcular el alcance.
                  </p>
                </div>
              </div>

              {/* Estado vacío sin generar */}
              <div className="p-8 rounded-2xl border border-dashed border-soft bg-zinc-50/30 /20 flex flex-col items-center justify-center text-center gap-3">
                <div className="size-11 rounded-full bg-zinc-100  flex items-center justify-center text-secondary-color">
                  <FileCheck className="size-5 text-secondary-color" />
                </div>
                <div className="flex flex-col gap-1 max-w-md">
                  <span className="text-xs font-bold text-primary-color">Universo no generado</span>
                  <p className="text-[11px] text-secondary-color">
                    El universo consolidado de identidades, cuentas y accesos se encuentra vacío hasta que se guarden los cambios y se resuelva la campaña.
                  </p>
                </div>
              </div>
            </>
          )}

          {/* Resumen de Configuración de la Campaña */}
          <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
            <div className="p-4 rounded-xl border border-soft bg-zinc-50/40 /40 flex flex-col gap-2">
              <span className="text-xs font-bold text-primary-color">Resumen de Parámetros</span>
              <div className="flex items-center justify-between text-xs py-1 border-b border-soft">
                <span className="text-secondary-color">Nombre:</span>
                <span className="font-semibold text-primary-color truncate max-w-[200px]">{formData.campaignName || '-'}</span>
              </div>
              <div className="flex items-center justify-between text-xs py-1 border-b border-soft">
                <span className="text-secondary-color">Fecha de ejecución:</span>
                <span className="font-semibold text-primary-color">{formData.dueDate || '-'}</span>
              </div>
              <div className="flex items-center justify-between text-xs py-1 border-b border-soft">
                <span className="text-secondary-color">Criterio Cierre:</span>
                <span className="font-semibold text-primary-color">{formData.requireFullDecision ? 'Estricto' : 'Parcial'}</span>
              </div>
              <div className="flex items-center justify-between text-xs py-1">
                <span className="text-secondary-color">Modo:</span>
                <Pill size="xs" variant="default">{formData.executionMode === 'RunNow' ? 'Inmediato' : 'Programado'}</Pill>
              </div>
            </div>

            <div className="p-4 rounded-xl border border-soft bg-zinc-50/40 /40 flex flex-col gap-2">
              <span className="text-xs font-bold text-primary-color">Dimensiones a evaluar</span>
              <div className="flex items-center justify-between text-xs py-1 border-b border-soft">
                <span className="text-secondary-color">Origen:</span>
                <span className="font-semibold text-primary-color">
                  {formData.includeAllOrg ? 'Toda la población activa' : `${formData.orgDimensions.length} `}
                </span>
              </div>
              <div className="flex items-center justify-between text-xs py-1 border-b border-soft">
                <span className="text-secondary-color">Alcance Técnico:</span>
                <span className="font-semibold text-primary-color">
                  {formData.includeAllTech ? 'Todo el catálogo activo' : `${formData.techDimensions.length} `}
                </span>
              </div>
            </div>
          </div>
        </div>
      )
    }
  ];

  return (
    <div className="flex flex-col gap-6 p-6 max-w-6xl mx-auto w-full">

      <header className="flex flex-col md:flex-row md:items-center justify-between gap-4 p-5 rounded-2xl border border-soft bg-white ">
        <div className="flex flex-col gap-1">
          <div className="flex items-center gap-2">
            <span className="text-xs font-bold uppercase tracking-wider text-secondary-color">
              Certificación de Accesos
            </span>
          </div>
          <h1 className="text-lg font-bold text-primary-color tracking-tight">
            {formData.campaignName || 'Nueva campaña de certificación'}
          </h1>
          <p className="text-xs text-secondary-color max-w-2xl">
            Proceso de <strong>auditoría de cumplimiento</strong> que
            intersecciona <strong>la población objetivo</strong>  con el alcance de <strong>accesos a evaluar</strong>, generando órdenes de revisión únicamente sobre los
            privilegios efectivos que coinciden en ambos criterios.
          </p>
        </div>
      </header>
      {/* Wizard Orquestador DRY con wizardRef para control programático */}
      <Wizard
        ref={wizardRef}
        steps={wizardSteps}
        orientation={viewMode}
        onComplete={handleFinish}
        finishLabel="Finalizar"
        extraActions={
          <div className="flex items-center gap-2">
            {initialData && (
              <Button
                type="button"
                variant="ghost"
                size="xs"
                onClick={handleSaveAsNew}
              >
                Guardar como nuevo
              </Button>
            )}

            <Button
              type="button"
              variant="ghost"
              size="xs"
              onClick={handleSaveDraft}
            >
              {initialData ? "Guardar cambios" : "Guardar borrador"}
            </Button>

            <Button
              type="button"
              variant="ghost"
              disabled={!isReady}
              size="xs"
              onClick={handleResolveAndPreview}
            >
              Vista Previa
            </Button>
          </div>
        }
      />
    </div>
  );
}

/**
 * Página Principal con SplitLayout que integra la Grilla de Campañas y la navegación fullscreen al Formulario.
 */
export function ScopeDimensionsLabPage() {
  const modalManager = useModalManager<CertificationCampaignRow>();
  const [search, setSearch] = useState('');
  const [statusFilter, setStatusFilter] = useState<string>('all');
  const [page, setPage] = useState(0);
  const pageSize = 20;

  const filteredRows = useMemo(() => {
    let list = INITIAL_CAMPAIGNS;
    if (statusFilter !== 'all') {
      list = list.filter((c) => c.status === statusFilter);
    }
    if (search.trim()) {
      const lower = normalizeSearchText(search);
      list = list.filter(
        (c) => normalizeSearchText(c.name).includes(lower) || normalizeSearchText(c.code).includes(lower)
      );
    }
    return list;
  }, [search, statusFilter]);

  const columns = useMemo<GridColDef<CertificationCampaignRow>[]>(() => [
    /*  {
       field: 'code',
       headerName: 'Código',
       width: 240,
       renderCell: (params) => (
         <span className="text-xs font-bold text-primary-color">
           {params.value}
         </span>
       ),
     }, */
    {
      field: 'name',
      headerName: 'Nombre',
      flex: 1,
      minWidth: 260,
      renderCell: (params) => (
        <span className="text-xs text-primary-color font-medium">
          {params.value}
        </span>
      ),
    },
    {
      field: 'status',
      headerName: 'Estado',
      width: 130,
      renderCell: (params) => {
        const isDraft = params.value === 'Draft';
        const isInProgress = params.value === 'InProgress';
        return (
          <Pill
            size="xs"
            variant="default"
          >
            {isDraft ? 'Borrador' : isInProgress ? 'En ejecución' : 'Finalizada'}
          </Pill>
        );
      },
    },
    {
      field: 'startDate',
      headerName: 'Inicio',
      width: 120,
      renderCell: (params) => (
        <span className="text-xs text-secondary-color font-normal">
          {params.value ?? '-'}
        </span>
      ),
    },
    {
      field: 'dueDate',
      headerName: 'Vencimiento',
      width: 130,
      renderCell: (params) => (
        <span className="text-xs text-secondary-color font-normal">
          {params.value ?? '—'}
        </span>
      ),
    },
    {
      field: 'actions',
      headerName: '',
      width: 60,
      sortable: false,
      filterable: false,
      renderCell: (params) => (
        <TableButtonDropdown
          buttons={[
            <EditButton
              key="edit"
              onClick={() => modalManager.openEdit(params.row)}
            />,
            <DeleteButton
              key="delete"
              onClick={() => { }}
            />,
          ]}
        />
      ),
    },
  ], [modalManager]);

  return (
    <PageContainer>
      <SplitLayout<CertificationCampaignRow>
        layoutMode="fullscreen"
        manager={modalManager}
        pageHeader={
          <PageHeader
            title="Procesos de certificación"
            description="Configuración y seguimiento de campañas de revisión periódica de accesos, roles y cumplimiento corporativo."
            actions={
              <Button
                variant="primary"
                size="md"
                onClick={modalManager.openModal}
              >
                Crear
              </Button>
            }
            icon={
              <UserCardIconBadge
                icon={<PlayCircle size={20} />}
                textColor="text-gray-700 h-[32px] w-[32px] p-[1px]"
                bgColor="bg-gray-100/90"
              />
            }
          />
        }
        rows={filteredRows}
        columns={columns}
        getRowId={(row) => row.id}
        total={filteredRows.length}
        page={page}
        pageSize={pageSize}
        onPageChange={setPage}
        searchSlot={
          <SearchInput
            value={search}
            onSearchChange={setSearch}
            placeholder="Buscar campañas..."
          />
        }
        filterSlot={
          <PillGroup
            groups={{
              id: 'status',
              options: [
                { label: 'Todos', value: 'all' },
                { label: 'Borrador', value: 'Draft' },
                { label: 'En ejecución', value: 'InProgress' },
                { label: 'Finalizadas', value: 'Completed' },
              ],
              value: statusFilter,
              onChange: (val) => setStatusFilter(val as string),
            }}
          />
        }
        actionsSlot={
          <RefreshButton
            onRefresh={() => { }}
            loading={false}
          />
        }
        createSlot={
          <ScopeDimensionsForm
            initialData={null}
            onComplete={() => void modalManager.closeModal()}
          />
        }
        editSlot={(item) => (
          <ScopeDimensionsForm
            initialData={item || modalManager.selectedItem}
            onComplete={() => void modalManager.closeModal()}
          />
        )}
      />
    </PageContainer>
  );
}

export default ScopeDimensionsLabPage;
