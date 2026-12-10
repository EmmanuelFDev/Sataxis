import { useQuery } from '@tanstack/react-query';
import { ExternalLink } from 'lucide-react';
import { Link } from 'react-router-dom';
import { accessModelChangeTaskNavigation } from '@/features/access-change-tasks/domain/accessChangeTasksNavigation';
import { api } from '@/services/api';
import { OperationalDrawerLayout } from '@/shared/ui/Drawer/OperationalDrawerLayout';
import { Pill } from '@/shared/ui/Pill/Pill';
import { describeChange, endpoint, listKey, type EditorContext } from './exclusions';

interface Decision {
  at: string; author: string; reason: string; scheduled: boolean; cancelled: boolean;
  added: string[]; removed: string[]; revokes: number; grants: number; retained: number; taskId?: string;
}

export function ExclusionHistory({ person, assignmentId, ruleId }: {
  person: string; assignmentId?: string; ruleId?: string;
}) {
  const params = new URLSearchParams({ personId: person, ...(assignmentId ? { assignmentId } : { ruleId: ruleId! }) });
  const history = useQuery({
    queryKey: [...listKey(person), 'history', params.toString()],
    staleTime: 0, refetchOnMount: 'always',
    queryFn: ({ signal }) => api.raw<Decision[]>(endpoint + '/history?' + params, { signal }),
  });
  if (history.error) return <p role="alert" className="text-xs text-destructive">{history.error.message}</p>;
  if (!history.data) return <p role="status" className="text-xs text-secondary-color">Consultando decisiones…</p>;
  if (!history.data.length) return <p className="text-xs text-secondary-color">Sin decisiones registradas para este origen.</p>;
  return (
    <ul className="space-y-2.5 list-none p-0 m-0">
      {history.data.map((event, index) => {
        const task = event.taskId && accessModelChangeTaskNavigation(event.taskId);
        const eventTitle = event.cancelled
          ? 'Preparación descartada al cancelar'
          : event.scheduled
            ? 'Cambio preparado'
            : 'Cambio aplicado';
        return (
          <li key={index} className="rounded-xl border border-soft bg-slate-50/50 p-3.5 text-sm space-y-2">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <div className="flex items-center gap-2">
                <Pill variant="slate" size="xs">{eventTitle}</Pill>
                <span className="text-xs text-secondary-color">
                  {new Date(event.at).toLocaleString('es-AR')} · {event.author}
                </span>
              </div>
              {task && (
                <Link
                  className="inline-flex items-center gap-1 text-xs font-medium text-blue-600 hover:underline"
                  to={task.to}
                  state={task.state}
                >
                  <span>Ver tarea relacionada</span>
                  <ExternalLink className="size-3" aria-hidden="true" />
                </Link>
              )}
            </div>
            {(event.added.length > 0 || event.removed.length > 0) && (
              <div className="space-y-0.5 text-xs text-primary-color">
                {event.added.map(name => <p key={'add' + name} className="m-0">Excluir · {name}</p>)}
                {event.removed.map(name => <p key={'remove' + name} className="m-0">Retirar exclusión · {name}</p>)}
              </div>
            )}
            <p className="m-0 whitespace-pre-wrap break-words text-xs text-secondary-color">{event.reason}</p>
            <p className="m-0 text-[11px] text-muted-foreground">Impacto previsto · {describeChange(event)}</p>
          </li>
        );
      })}
    </ul>
  );
}

export function ExclusionHistoryDrawer({ editor, onClose }: { editor: EditorContext; onClose: () => void }) {
  return <OperationalDrawerLayout open onClose={onClose} width="compact"
    title="Historial de exclusiones" subtitle={editor.title}>
    <div className="p-5 text-sm"><ExclusionHistory person={editor.context.personId!} assignmentId={editor.context.assignmentId} /></div>
  </OperationalDrawerLayout>;
}
