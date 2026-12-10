import { Button } from '@/components/ui/button';
import { Loader } from '@/components/ui/Loaders/Loader';
import { SplitLayoutContext } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import { ActionModalLayout } from '@/shared/ui/Modal';
import type { AgileRoleConfigurationSummary } from '../domain/agileRoleConfiguration.types';
import { useAgileRoleConfigurationDetail } from '../hooks/useAgileRoleConfigurationDetail';
import { AgileRoleConfigurationDetails } from './AgileRoleConfigurationDetails';

export interface AgileRoleConfigurationDetailsModalProps {
  open: boolean;
  item: AgileRoleConfigurationSummary;
  onClose: () => void;
}

function DetailsModalContent({
  item,
  onClose,
}: Omit<AgileRoleConfigurationDetailsModalProps, 'open'>) {
  const detailQuery = useAgileRoleConfigurationDetail(item);

  return (
    <ActionModalLayout
      open
      hasTabs
      modalHeight="compact"
      modalWidth="medium"
      className="shrink-0"
      bodyClassName="flex flex-col flex-1 min-h-0 overflow-hidden"
      onClose={onClose}
      title="Detalle de configuración técnica"
      subtitle={`${item.agileRoleName} en ${item.structureName}`}
      footer={(
        <Button
          type="button"
          variant="ghost"
          size="sm"
          onClick={onClose}
        >
          Cerrar
        </Button>
      )}
    >
      {detailQuery.isLoading ? (
        <div className="flex min-h-[420px] items-center justify-center">
          <Loader type="spinner" size={28} withWrapper={false} />
        </div>
      ) : detailQuery.isError || !detailQuery.data ? (
        <div role="alert" className="flex min-h-[180px] items-center justify-center text-sm text-secondary-color">
          No se pudo cargar la composición técnica de la configuración.
        </div>
      ) : (
        <AgileRoleConfigurationDetails detail={detailQuery.data} />
      )}
    </ActionModalLayout>
  );
}

export function AgileRoleConfigurationDetailsModal(props: AgileRoleConfigurationDetailsModalProps) {
  if (!props.open) return null;

  return (
    <SplitLayoutContext.Provider value={null}>
      <DetailsModalContent item={props.item} onClose={props.onClose} />
    </SplitLayoutContext.Provider>
  );
}
