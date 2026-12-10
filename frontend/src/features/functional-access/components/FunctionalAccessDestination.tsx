import { TechnicalAccessScopeFilters } from '@/features/catalog/TechnicalAccessScopeFilters';
import type { EnterpriseLookupItem } from '@/features/catalog/enterpriseLookupModel';
import type { TechnicalAccessScopeLookupItem } from '@/features/catalog/technicalAccessRepository';
import type { FunctionalAccessDraftSession } from '../functionalAccessDraftSession';

interface Props {
  application: EnterpriseLookupItem[];
  connector: EnterpriseLookupItem[];
  updateApplication: (items: EnterpriseLookupItem[]) => void;
  updateConnector: (items: EnterpriseLookupItem[]) => void | Promise<void>;
  disabled: boolean;
  errors?: Record<string, string>;
  draftSession?: FunctionalAccessDraftSession;
}

function selection(item?: TechnicalAccessScopeLookupItem): EnterpriseLookupItem[] {
  return item ? [{ ...item, secondary: item.secondary ?? undefined,
    description: item.description ?? undefined, kind: item.kind ?? undefined }] : [];
}
function scopeItem(item: EnterpriseLookupItem): TechnicalAccessScopeLookupItem {
  return { id: item.id, name: item.name, code: item.code, secondary: item.secondary ?? null,
    description: item.description ?? null, kind: item.kind ?? null };
}

export function FunctionalAccessDestination({ application, connector, updateApplication, updateConnector, disabled, errors, draftSession }: Props) {
  return <TechnicalAccessScopeFilters
    draftScope={draftSession ? { application: scopeItem(draftSession.application), connectors: draftSession.connectors.map(scopeItem) } : undefined}
    namePrefix="technical-access-destination"
    presentation="definition"
    businessApplicationId={application[0]?.id ?? null}
    connectorId={connector[0]?.id ?? null}
    selectedApplication={application[0] ? { value: application[0].id, label: application[0].name } : null}
    selectedConnector={connector[0] ? { value: connector[0].id, label: connector[0].name } : null}
    onBusinessApplicationChange={(_, __, item) => updateApplication(selection(item))}
    onConnectorChange={(_, __, item) => void updateConnector(selection(item))}
    disabled={disabled}
    applicationError={errors?.businessApplicationId}
    connectorError={errors?.connectorId}
  />;
}
