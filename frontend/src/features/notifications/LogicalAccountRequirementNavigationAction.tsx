import { useState } from 'react';
import { Loader2, Wrench } from 'lucide-react';
import { useNavigate } from 'react-router-dom';
import Button from '@/components/ui/AxisButton/Button';
import { getAccessDeviation } from '@/features/access-deviations/api/accessDeviationsRepository';
import { useToastNotification } from '@/shared/hooks/useToastNotification';

interface LogicalAccountRequirementNavigationActionProps {
  deviationId: string;
  disabled?: boolean;
}

function useLogicalAccountRequirementNavigation(deviationId: string, disabled: boolean) {
  const navigate = useNavigate();
  const [loading, setLoading] = useState(false);
  const { notifyError } = useToastNotification();

  const resolve = async () => {
    if (disabled || loading) return;
    setLoading(true);
    try {
      const deviation = await getAccessDeviation(deviationId);
      if (!deviation.personId) throw new Error('El requisito no identifica la Identidad que debe resolverlo.');
      navigate('/persons', {
        state: {
          personId: deviation.personId,
          mode: 'view',
          personTab: 'accounts',
          resolveLogicalAccountDeviationId: deviationId,
        },
      });
    } catch (error) {
      notifyError(error, 'No se pudo abrir la Identidad asociada');
      setLoading(false);
    }
  };

  return { loading, resolve };
}

export function LogicalAccountRequirementNavigationAction({
  deviationId,
  disabled = false,
}: LogicalAccountRequirementNavigationActionProps) {
  const { loading, resolve } = useLogicalAccountRequirementNavigation(deviationId, disabled);

  return <section className="flex flex-col gap-2 border-t border-soft py-4" aria-label="Resolver Cuenta pendiente">
    <h3 className="m-0 text-sm font-semibold text-primary-color">Resolver la Cuenta de esta Identidad</h3>
    <p className="m-0 text-sm text-secondary-color">
      Abrí la Identidad relacionada y completá la Cuenta que recibirá los accesos pendientes.
    </p>
    <div>
      <Button type="button" size="sm" disabled={disabled || loading} onClick={() => void resolve()}>
        {loading && <Loader2 className="size-4 animate-spin" aria-hidden="true" />}
        Resolver Cuenta
      </Button>
    </div>
  </section>;
}

export function LogicalAccountRequirementQuickAction({
  deviationId,
  disabled = false,
}: LogicalAccountRequirementNavigationActionProps) {
  const { loading, resolve } = useLogicalAccountRequirementNavigation(deviationId, disabled);
  return <button
    type="button"
    disabled={disabled || loading}
    title="Resolver Cuenta pendiente"
    className="inline-flex items-center gap-1 rounded-md border border-zinc-200/80 bg-[#f7f7f8] px-2 py-0.5 text-[11px] font-medium text-secondary-color transition-colors hover:border-zinc-300 hover:text-primary-color disabled:pointer-events-none disabled:opacity-40"
    onClick={event => { event.stopPropagation(); void resolve(); }}
    onDoubleClick={event => event.stopPropagation()}
  >
    {loading ? <Loader2 className="size-3 animate-spin" aria-hidden="true" /> : <Wrench className="size-3" aria-hidden="true" />}
    <span>Resolver</span>
  </button>;
}
