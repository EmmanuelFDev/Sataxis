import type { ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { actionGovernanceEntityLabel } from '@/features/access-approval-policy/domain/actionGovernancePresentation';

type WaitingResourceReference = {
  entityType?: string;
  entityId?: string;
  displayName?: string;
  secondaryText?: string;
};

type WaitingResourceNavigation =
  | { to: '/persons'; state: { personId: string; mode: 'view' } }
  | { to: '/accounts'; state: { accountId: string; mode: 'view' } }
  | { to: '/connectors'; state: { connectorId: string; mode: 'view' } }
  | { to: '/technicalconnections'; state: { technicalConnectionId: string; mode: 'view' } }
  | { to: '/certification-process'; state: { campaignId: string; mode: 'edit' } }
  | { to: '/organizationunits'; state: { organizationUnitId: string; mode: 'view' } }
  | { to: '/positions'; state: { positionId: string; mode: 'view' } }
  | { to: '/laborroles'; state: { laborRoleId: string; mode: 'view' } };

export function WaitingResourceReferenceLink({
  reference,
  fallback,
  showType = false,
}: {
  reference?: WaitingResourceReference | null;
  fallback: ReactNode;
  showType?: boolean;
}) {
  if (!reference?.entityId) return <>{fallback}</>;
  const name = reference.displayName?.trim() || reference.entityId;
  const publicId = `ID público: ${reference.entityId}`;
  const translatedType = reference.entityType ? actionGovernanceEntityLabel(reference.entityType) : '';
  const typeLabel = translatedType === reference.entityType ? 'Recurso' : translatedType;
  const displayName = showType && name === reference.entityId ? publicId : name;
  const label = showType && typeLabel ? `${typeLabel}: ${displayName}` : displayName;
  const title = [publicId, reference.secondaryText].filter(Boolean).join(' · ');
  const target = referenceTarget(reference.entityType, reference.entityId);
  return target
    ? <Link to={target.to} state={target.state} title={title} onClick={event => event.stopPropagation()}>{label}</Link>
    : <span title={`${title}. Esta entidad no tiene una pantalla de detalle directo.`}>{name === reference.entityId ? (showType ? label : publicId) : `${label} · ${publicId}`}</span>;
}

function referenceTarget(
  entityType: string | undefined,
  entityId: string,
): WaitingResourceNavigation | null {
  switch (entityType) {
    case 'Person': return { to: '/persons', state: { personId: entityId, mode: 'view' } };
    case 'Account': return { to: '/accounts', state: { accountId: entityId, mode: 'view' } };
    case 'Connector': return { to: '/connectors', state: { connectorId: entityId, mode: 'view' } };
    case 'TechnicalConnection': return { to: '/technicalconnections', state: { technicalConnectionId: entityId, mode: 'view' } };
    case 'CertificationCampaign': return { to: '/certification-process', state: { campaignId: entityId, mode: 'edit' } };
    case 'OrganizationUnit': return { to: '/organizationunits', state: { organizationUnitId: entityId, mode: 'view' } };
    case 'Position': return { to: '/positions', state: { positionId: entityId, mode: 'view' } };
    case 'LaborRole': return { to: '/laborroles', state: { laborRoleId: entityId, mode: 'view' } };
    default: return null;
  }
}
