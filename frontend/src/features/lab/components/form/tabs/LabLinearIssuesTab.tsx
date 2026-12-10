import { cn } from '@/lib/utils';
import {
  DataTable,
  DATA_TABLE_GROUP_BACKGROUNDS,
  type DataTableColDef,
  type DataTableGroupDefinition,
  type DataTableRenderCellParams,
  type DataTableRowGrouping,
  horizontalTransformTemplate,
} from '@/shared/ui/DataTable';
import { motion } from 'framer-motion';
import {
  AlertCircle,
  Calendar,
  ChevronUp,
  Circle,
  CircleDot,
  GitPullRequest,
  Layers,
  MoreHorizontal,
  Tag,
} from 'lucide-react';
import { useMemo, useState } from 'react';

// Icono de barras de nivel estilo Linear
function LinearBarsIcon({ className }: { className?: string }) {
  return (
    <svg viewBox="0 0 16 16" width="14" height="14" fill="currentColor" className={className}>
      <rect x="2" y="9" width="2.5" height="5" rx="0.8" />
      <rect x="6.5" y="6" width="2.5" height="8" rx="0.8" />
      <rect x="11" y="3" width="2.5" height="11" rx="0.8" />
    </svg>
  );
}

// Icono de triángulo de prioridad
function TriangleIcon({ className }: { className?: string }) {
  return (
    <svg
      viewBox="0 0 24 24"
      width="1em"
      height="1em"
      stroke="currentColor"
      fill="currentColor"
      strokeWidth="1.5"
      strokeLinecap="round"
      strokeLinejoin="round"
      className={className}
    >
      <path d="M13.73 4a2 2 0 0 0-3.46 0l-8 14A2 2 0 0 0 4 21h16a2 2 0 0 0 1.73-3Z" />
    </svg>
  );
}

// Contrato de datos para el demo de issues
export interface LinearIssueItem {
  id: string;
  status: 'In Review' | 'In Progress' | 'Todo';
  iconType: 'bars' | 'alert' | 'dots';
  title: string;
  branch: {
    number: string;
    variant: 'emerald' | 'slate' | 'rose';
  };
  tag: {
    label: string;
    dotColor: string;
  };
  priority: number;
  date: string;
  assignees: {
    name: string;
    initials: string;
    bg: string;
  }[];
}

const MOCK_ISSUES: LinearIssueItem[] = [
  // In Review
  {
    id: 'issue-1184',
    status: 'In Review',
    iconType: 'bars',
    title: 'Cache map tiles for the last region viewed',
    branch: { number: '#1184', variant: 'emerald' },
    tag: { label: 'Performance', dotColor: 'bg-amber-500' },
    priority: 2,
    date: 'Mar 12',
    assignees: [
      { name: 'Elena Ramos', initials: 'ER', bg: 'bg-emerald-600' },
      { name: 'Lucas Meyer', initials: 'LM', bg: 'bg-amber-600' },
    ],
  },
  {
    id: 'issue-1179',
    status: 'In Review',
    iconType: 'bars',
    title: 'Write the copy for the location prompt',
    branch: { number: '#1179', variant: 'emerald' },
    tag: { label: 'Design', dotColor: 'bg-pink-500' },
    priority: 1,
    date: 'Mar 6',
    assignees: [
      { name: 'Sofia Torres', initials: 'ST', bg: 'bg-rose-600' },
      { name: 'Ana Benitez', initials: 'AB', bg: 'bg-indigo-600' },
    ],
  },
  {
    id: 'issue-1172',
    status: 'In Review',
    iconType: 'bars',
    title: 'Larger type in the route sheet',
    branch: { number: '#1172', variant: 'slate' },
    tag: { label: 'Design', dotColor: 'bg-pink-500' },
    priority: 1,
    date: 'Mar 6',
    assignees: [
      { name: 'Diego Silva', initials: 'DS', bg: 'bg-blue-600' },
      { name: 'Carla Navarro', initials: 'CN', bg: 'bg-purple-600' },
      { name: 'Martin Garcia', initials: 'MG', bg: 'bg-teal-600' },
    ],
  },

  // In Progress
  {
    id: 'issue-1168',
    status: 'In Progress',
    iconType: 'alert',
    title: 'Resolve pin conflicts between devices',
    branch: { number: '#1168', variant: 'emerald' },
    tag: { label: 'Bug', dotColor: 'bg-rose-500' },
    priority: 3,
    date: 'Mar 6',
    assignees: [
      { name: 'Valeria Perez', initials: 'VP', bg: 'bg-orange-600' },
      { name: 'Tomas Alvarez', initials: 'TA', bg: 'bg-cyan-600' },
    ],
  },
  {
    id: 'issue-1161',
    status: 'In Progress',
    iconType: 'bars',
    title: 'Download regions over Wi-Fi only',
    branch: { number: '#1161', variant: 'slate' },
    tag: { label: 'Feature', dotColor: 'bg-purple-500' },
    priority: 2,
    date: 'Mar 9',
    assignees: [
      { name: 'Camila Rojas', initials: 'CR', bg: 'bg-pink-600' },
    ],
  },
  {
    id: 'issue-1157',
    status: 'In Progress',
    iconType: 'bars',
    title: 'Invite people to a list by link',
    branch: { number: '#1157', variant: 'rose' },
    tag: { label: 'Feature', dotColor: 'bg-purple-500' },
    priority: 2,
    date: 'Mar 11',
    assignees: [
      { name: 'Juan Garcia', initials: 'JG', bg: 'bg-emerald-700' },
      { name: 'Lucia Sosa', initials: 'LS', bg: 'bg-violet-600' },
      { name: 'Mateo Costa', initials: 'MC', bg: 'bg-amber-700' },
    ],
  },

  // Todo
  {
    id: 'issue-1150',
    status: 'Todo',
    iconType: 'bars',
    title: 'Drop deleted pins after thirty days',
    branch: { number: '#1150', variant: 'slate' },
    tag: { label: 'Sync', dotColor: 'bg-sky-500' },
    priority: 1,
    date: 'Apr 14',
    assignees: [
      { name: 'Nicolas Lopez', initials: 'NL', bg: 'bg-sky-600' },
      { name: 'Facundo Mora', initials: 'FM', bg: 'bg-lime-700' },
    ],
  },
  {
    id: 'issue-1146',
    status: 'Todo',
    iconType: 'bars',
    title: "Rotate the sync service's signing keys",
    branch: { number: '#1146', variant: 'rose' },
    tag: { label: 'Sync', dotColor: 'bg-sky-500' },
    priority: 1,
    date: 'Apr 14',
    assignees: [
      { name: 'Julieta Acosta', initials: 'JA', bg: 'bg-fuchsia-600' },
      { name: 'Agustin Peña', initials: 'AP', bg: 'bg-slate-600' },
    ],
  },
  {
    id: 'issue-1141',
    status: 'Todo',
    iconType: 'bars',
    title: 'Check contrast on the night map style',
    branch: { number: '#1141', variant: 'slate' },
    tag: { label: 'Design', dotColor: 'bg-pink-500' },
    priority: 1,
    date: 'Apr 9',
    assignees: [
      { name: 'Paula Navarro', initials: 'PN', bg: 'bg-rose-500' },
    ],
  },
  {
    id: 'issue-1137',
    status: 'Todo',
    iconType: 'dots',
    title: 'Restore a backup to a fresh account',
    branch: { number: '#1137', variant: 'emerald' },
    tag: { label: 'Bug', dotColor: 'bg-rose-500' },
    priority: 2,
    date: 'Mar 18',
    assignees: [
      { name: 'Gonzalo Torres', initials: 'GT', bg: 'bg-green-600' },
      { name: 'Bruno Diaz', initials: 'BD', bg: 'bg-blue-700' },
    ],
  },
];

// Píldora de Rama / PR con variantes de color
function BranchBadge({ branch }: { branch: LinearIssueItem['branch'] }) {
  const colorStyles = {
    emerald: 'bg-emerald-500/10 text-emerald-700  border-emerald-500/30',
    slate: 'bg-slate-500/10 text-slate-700 dark:text-slate-300 border-slate-500/30',
    rose: 'bg-rose-500/10 text-rose-700  border-rose-500/30',
  }[branch.variant];

  return (
    <span
      className={cn(
        'inline-flex items-center gap-1 px-2 py-0.5 rounded-full text-[11px] font-medium border select-none transition-colors shadow-xs shrink-0',
        colorStyles
      )}
    >
      <GitPullRequest className="size-3 shrink-0" />
      <span>{branch.number}</span>
    </span>
  );
}

// Píldora de Categoría / Tag
function TagBadge({ tag }: { tag: LinearIssueItem['tag'] }) {
  return (
    <span className="inline-flex items-center gap-1.5 px-2.5 py-0.5 rounded-full text-xs text-neutral-700 dark:text-neutral-300 border border-neutral-200/90 dark:border-neutral-700/80 bg-white/70 dark:bg-neutral-800/70 select-none shadow-xs shrink-0">
      <span className={cn('size-1.5 rounded-full shrink-0', tag.dotColor)} />
      <span className="font-normal">{tag.label}</span>
    </span>
  );
}

// Avatares superpuestos
function AssigneeAvatars({
  assignees,
  issueId,
  isNarrow,
}: {
  assignees: LinearIssueItem['assignees'];
  issueId: string;
  isNarrow?: boolean;
}) {
  const primary = assignees[0];

  if (isNarrow) {
    return (
      <div className="flex items-center justify-end shrink-0 select-none">
        <motion.span
          layoutId={`linear-issue-avatar-${issueId}`}
          transition={{ layout: { duration: 0.28, ease: [0.16, 1, 0.3, 1] } }}
          transformTemplate={horizontalTransformTemplate}
          title={primary.name}
          className={cn(
            'inline-flex size-5 shrink-0 items-center justify-center rounded-full text-[9px] font-semibold text-white ring-1.5 ring-white dark:ring-neutral-900 shadow-xs',
            primary.bg
          )}
        >
          {primary.initials}
        </motion.span>
      </div>
    );
  }

  return (
    <div className="-space-x-1.5 flex items-center justify-end w-full pr-1 select-none">
      {assignees.map((user, idx) => {
        if (idx === 0) {
          return (
            <motion.span
              key={idx}
              layoutId={`linear-issue-avatar-${issueId}`}
              transition={{ layout: { duration: 0.28, ease: [0.16, 1, 0.3, 1] } }}
              transformTemplate={horizontalTransformTemplate}
              title={user.name}
              className={cn(
                'inline-flex size-5 shrink-0 items-center justify-center rounded-full text-[9px] font-semibold text-white ring-1.5 ring-white dark:ring-neutral-900 shadow-xs relative z-10',
                user.bg
              )}
            >
              {user.initials}
            </motion.span>
          );
        }

        return (
          <span
            key={idx}
            title={user.name}
            className={cn(
              'inline-flex size-5 shrink-0 items-center justify-center rounded-full text-[9px] font-semibold text-white ring-1.5 ring-white dark:ring-neutral-900 shadow-xs',
              user.bg
            )}
          >
            {user.initials}
          </span>
        );
      })}
    </div>
  );
}

// Definición de grupos de estado
const ISSUE_GROUPS: DataTableGroupDefinition<'In Review' | 'In Progress' | 'Todo'>[] = [
  {
    type: 'In Review',
    title: 'In Review',
    icon: <CircleDot className="size-4 text-emerald-600" />,
    backgroundClassName: `${DATA_TABLE_GROUP_BACKGROUNDS.default} rounded-xl my-1`,
  },
  {
    type: 'In Progress',
    title: 'In Progress',
    icon: <CircleDot className="size-4 text-amber-500" />,
    backgroundClassName: `${DATA_TABLE_GROUP_BACKGROUNDS.default} rounded-xl my-1`,
  },
  {
    type: 'Todo',
    title: 'Todo',
    icon: <Circle className="size-4 text-neutral-400" />,
    backgroundClassName: `${DATA_TABLE_GROUP_BACKGROUNDS.default} rounded-xl my-1`,
  },
];

export function LabLinearIssuesTab() {
  const [activeSubTab, setActiveSubTab] = useState<'Overview' | 'Activity' | 'Issues'>('Issues');

  const columns = useMemo<DataTableColDef<LinearIssueItem>[]>(() => [
    {
      field: 'title',
      headerName: 'Título',
      flex: 1,
      minWidth: 160,
      renderCell: ({ row, isFieldVisible }: DataTableRenderCellParams<LinearIssueItem>) => {
        const isNarrow = !(isFieldVisible?.('branch') ?? true);

        return (
          <div className="flex items-center gap-2.5 h-full min-w-0 w-full overflow-hidden">
            {/* En vista ancha: icono izquierdo según tipo; en vista estrecha desaparece según la captura */}
            {!isNarrow && (
              row.iconType === 'alert' ? (
                <span className="size-4 shrink-0 rounded-full bg-rose-500 flex items-center justify-center text-white shadow-xs">
                  <AlertCircle className="size-3.5 fill-rose-500 stroke-white stroke-2" />
                </span>
              ) : row.iconType === 'dots' ? (
                <MoreHorizontal className="size-4 text-neutral-400 shrink-0" />
              ) : (
                <LinearBarsIcon className="text-neutral-400 shrink-0" />
              )
            )}

            {/* Texto del título */}
            <span className="truncate text-[13px] font-normal text-neutral-800 dark:text-neutral-200">
              {row.title}
            </span>

            {/* En vista estrecha (< 540px): PR badge y Prioridad se agrupan aquí inline con Shared Element Transition */}
            {isNarrow && (
              <>
                <motion.div
                  layoutId={`linear-issue-branch-${row.id}`}
                  transition={{ layout: { duration: 0.28, ease: [0.16, 1, 0.3, 1] } }}
                  transformTemplate={horizontalTransformTemplate}
                  className="shrink-0 ml-1 inline-flex items-center"
                >
                  <BranchBadge branch={row.branch} />
                </motion.div>

                <motion.div
                  layoutId={`linear-issue-priority-${row.id}`}
                  transition={{ layout: { duration: 0.28, ease: [0.16, 1, 0.3, 1] } }}
                  transformTemplate={horizontalTransformTemplate}
                  className="shrink-0 ml-1.5 inline-flex items-center gap-1 text-xs text-neutral-500 font-medium"
                >
                  <TriangleIcon className="size-2.5 text-neutral-400" />
                  <span>{row.priority}</span>
                </motion.div>
              </>
            )}
          </div>
        );
      },
    },
    {
      field: 'branch',
      headerName: 'Rama / PR',
      width: 95,
      minWidth: 90,
      responsive: { minContainerWidth: 650 },
      renderHeader: () => (
        <div className="flex items-center">
          <GitPullRequest className="size-4 text-neutral-400" />
        </div>
      ),
      renderCell: ({ row, isFieldVisible }: DataTableRenderCellParams<LinearIssueItem>) => {
        const isVisible = isFieldVisible?.('branch') ?? true;
        if (!isVisible) return null;

        return (
          <motion.div
            layoutId={`linear-issue-branch-${row.id}`}
            transition={{ layout: { duration: 0.28, ease: [0.16, 1, 0.3, 1] } }}
            transformTemplate={horizontalTransformTemplate}
            className="h-full flex items-center"
          >
            <BranchBadge branch={row.branch} />
          </motion.div>
        );
      },
    },
    {
      field: 'tag',
      headerName: 'Etiqueta',
      width: 125,
      minWidth: 115,
      responsive: { minContainerWidth: 840 },
      renderHeader: () => (
        <div className="flex items-center">
          <Tag className="size-4 text-neutral-400" />
        </div>
      ),
      renderCell: ({ row }: DataTableRenderCellParams<LinearIssueItem>) => (
        <div className="h-full flex items-center">
          <TagBadge tag={row.tag} />
        </div>
      ),
    },
    {
      field: 'priority',
      headerName: 'Prioridad',
      width: 65,
      minWidth: 55,
      responsive: { minContainerWidth: 650 },
      renderHeader: () => (
        <div className="flex items-center">
          <TriangleIcon className="size-3.5 text-neutral-400" />
        </div>
      ),
      renderCell: ({ row, isFieldVisible }: DataTableRenderCellParams<LinearIssueItem>) => {
        const isVisible = isFieldVisible?.('priority') ?? true;
        if (!isVisible) return null;

        return (
          <motion.div
            layoutId={`linear-issue-priority-${row.id}`}
            transition={{ layout: { duration: 0.28, ease: [0.16, 1, 0.3, 1] } }}
            transformTemplate={horizontalTransformTemplate}
            className="h-full flex items-center gap-1 text-xs text-neutral-500 font-medium"
          >
            <TriangleIcon className="size-2.5 text-neutral-400" />
            <span>{row.priority}</span>
          </motion.div>
        );
      },
    },
    {
      field: 'date',
      headerName: 'Fecha',
      width: 75,
      minWidth: 65,
      responsive: { minContainerWidth: 650 },
      renderHeader: () => (
        <div className="flex items-center">
          <Calendar className="size-4 text-neutral-400" />
        </div>
      ),
      renderCell: ({ row, isFieldVisible }: DataTableRenderCellParams<LinearIssueItem>) => {
        const isVisible = isFieldVisible?.('date') ?? true;
        if (!isVisible) return null;

        return (
          <motion.div
            layoutId={`linear-issue-date-${row.id}`}
            transition={{ layout: { duration: 0.28, ease: [0.16, 1, 0.3, 1] } }}
            transformTemplate={horizontalTransformTemplate}
            className="h-full flex items-center text-xs text-neutral-500 font-normal truncate"
          >
            {row.date}
          </motion.div>
        );
      },
    },
    {
      field: 'assignees',
      headerName: 'Asignados',
      width: 110,
      minWidth: 90,
      renderHeader: () => (
        <div className="flex items-center justify-end w-full pr-1">
          <ChevronUp className="size-4 text-neutral-400" />
        </div>
      ),
      renderCell: ({ row, isFieldVisible }: DataTableRenderCellParams<LinearIssueItem>) => {
        const isNarrow = !(isFieldVisible?.('date') ?? true);

        if (isNarrow) {
          return (
            <div className="h-full flex items-center justify-end gap-3 w-full pr-1">
              <motion.div
                layoutId={`linear-issue-date-${row.id}`}
                transition={{ layout: { duration: 0.28, ease: [0.16, 1, 0.3, 1] } }}
                transformTemplate={horizontalTransformTemplate}
                className="text-xs text-neutral-500 font-normal shrink-0"
              >
                {row.date}
              </motion.div>
              <AssigneeAvatars assignees={row.assignees} issueId={row.id} isNarrow />
            </div>
          );
        }

        return (
          <div className="h-full flex items-center justify-end w-full">
            <AssigneeAvatars assignees={row.assignees} issueId={row.id} />
          </div>
        );
      },
    },
  ], []);

  const rowGrouping = useMemo<DataTableRowGrouping<LinearIssueItem>>(() => ({
    getRowType: (row) => row.status,
    groups: ISSUE_GROUPS,
    groupHeadersWithColumns: true,
    showCount: true,
    hideGroupChevron: true,
    collapsible: true,
  }), []);

  return (
    <div className="w-full flex flex-col py-2 select-text">
      {/* Contenedor del Demo con el estilo idéntico a las capturas */}
      <div className="w-full bg-white dark:bg-neutral-900 border border-neutral-200/90 dark:border-neutral-800 rounded-2xl shadow-sm p-4 flex flex-col gap-2 overflow-hidden">
        {/* Header con tabs (Overview, Activity, Issues) y Layers */}
        <div className="flex items-center justify-between border-b border-soft pb-2.5 px-1 select-none">
          <div className="flex items-center gap-1">
            {(['Overview', 'Activity', 'Issues'] as const).map((tab) => (
              <button
                key={tab}
                type="button"
                onClick={() => setActiveSubTab(tab)}
                className={cn(
                  'px-3 py-1 rounded-full text-xs font-medium transition-colors',
                  activeSubTab === tab
                    ? 'bg-neutral-100 dark:bg-neutral-800 text-neutral-900 dark:text-neutral-100 shadow-xs'
                    : 'text-neutral-500 hover:text-neutral-800 dark:hover:text-neutral-200'
                )}
              >
                {tab}
              </button>
            ))}
          </div>

          <div className="flex items-center gap-2">
            <button
              type="button"
              title="Capas / Vista"
              className="p-1 rounded-md text-neutral-400 hover:text-neutral-700 dark:hover:text-neutral-200 transition-colors"
            >
              <Layers className="size-4" />
            </button>
          </div>
        </div>

        {/* Tabla DataTable configurada para el demo a 100% de ancho */}
        <div className="w-full flex-1 min-h-[380px]">
          <DataTable<LinearIssueItem>
            rows={MOCK_ISSUES}
            columns={columns}
            getRowId={(row) => row.id}
            rowGrouping={rowGrouping}
            groupHeadersWithColumns
            rowHeight={48}
            rowDividers={false}
            showColumnHeaders
            disableHorizontalScroll
            className="w-full bg-transparent border-none shadow-none"
          />
        </div>
      </div>
    </div>
  );
}
