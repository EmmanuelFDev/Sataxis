import { useState, useEffect, useCallback, useRef } from 'react';
import { SHOW_ORPHAN_REFERENCES } from '@/shared/constants/orphanPresentation';
import type { AnyRecord } from '@/utils/display';
import type {
  HierarchyNode,
} from '../domain/certificationHierarchy.types';
import type { CertificationPersonReadSummary } from '../domain/certificationPersonRead.types';
import type { CertificationHierarchyLoadingPolicy } from '../domain/certificationHierarchyLoadingPolicy';
import {
  useCertificationHierarchyEngine,
  type CertificationHierarchyEngine,
} from '../hooks/useCertificationHierarchyEngine';
import { certificationHierarchyRepository } from '../api/certificationHierarchyRepository';
import { CertificationHierarchyTreeTable } from './CertificationHierarchyTreeTable';
import { CertificationHierarchyOrphans } from './CertificationHierarchyOrphans';
import { CertificationHierarchyPersonDrawer } from './CertificationHierarchyPersonDrawer';

const DEFAULT_HIERARCHY_LOADING_POLICY = {
  mode: 'viewport',
  maxAutoExpandDepth: 0,
  observerSettleMs: 20,
} satisfies CertificationHierarchyLoadingPolicy;

export interface CertificationHierarchyPanelProps {
  runId: string;
  ianaTimeZone: string;
  evaluations?: AnyRecord[];
  personResults?: unknown[];
  technicalScopeApplications?: unknown[];
  evidenceSources?: unknown[];
  engine?: CertificationHierarchyEngine;
  initialLoadDepth?: number;
  initialExpandedDepth?: number;
  initialOrphanCount?: number;
  loadingPolicy?: CertificationHierarchyLoadingPolicy;
}

type ResolvedCertificationHierarchyPanelProps = Omit<CertificationHierarchyPanelProps, 'loadingPolicy'> & {
  loadingPolicy: CertificationHierarchyLoadingPolicy;
};

/**
 * Panel principal de Jerarquía de Certificación.
 * Actúa puramente como componente de composición entre la tabla jerárquica plana,
 * la sección de cuentas huérfanas bajo demanda y el drawer lateral de detalle.
 */
export function CertificationHierarchyPanel(props: CertificationHierarchyPanelProps) {
  const resolvedProps: ResolvedCertificationHierarchyPanelProps = {
    ...props,
    loadingPolicy: props.loadingPolicy ?? DEFAULT_HIERARCHY_LOADING_POLICY,
  };
  if (resolvedProps.engine) {
    return <CertificationHierarchyPanelContent {...resolvedProps} engine={resolvedProps.engine} />;
  }
  return <CertificationHierarchyPanelWithInternalEngine {...resolvedProps} />;
}

function CertificationHierarchyPanelWithInternalEngine(props: ResolvedCertificationHierarchyPanelProps) {
  const engine = useCertificationHierarchyEngine({
    runId: props.runId,
    initialLoadDepth: props.initialLoadDepth ?? 0,
    initialExpandedDepth: props.initialExpandedDepth ?? 0,
    initialOrphanCount: props.initialOrphanCount,
    evaluations: props.evaluations ?? [],
    personResults: props.personResults ?? [],
    technicalScopeApplications: props.technicalScopeApplications ?? [],
    evidenceSources: props.evidenceSources ?? [],
  });

  return <CertificationHierarchyPanelContent {...props} engine={engine} />;
}

function CertificationHierarchyPanelContent({
  runId,
  loadingPolicy,
  ianaTimeZone,
  engine,
}: ResolvedCertificationHierarchyPanelProps & { engine: CertificationHierarchyEngine }) {
  const [selectedPersonNode, setSelectedPersonNode] = useState<HierarchyNode | null>(null);
  const [personDetail, setPersonDetail] = useState<CertificationPersonReadSummary | null>(null);
  const [personDetailLoading, setPersonDetailLoading] = useState(false);
  const [personDetailError, setPersonDetailError] = useState('');
  const beforeClose = useRef<(() => Promise<boolean>) | null>(null);
  const registerBeforeClose = useCallback((guard: (() => Promise<boolean>) | null) => { beforeClose.current = guard; }, []);

  // Limpiar selección de Persona al cambiar la ejecución
  useEffect(() => {
    setSelectedPersonNode(null);
    setPersonDetail(null);
    setPersonDetailError('');
  }, [runId]);

  async function openPersonDetail(node: HierarchyNode) {
    const personId = node.person?.id;
    if (!runId || !personId) return;
    if (beforeClose.current && !await beforeClose.current()) return;

    setSelectedPersonNode(node);
    setPersonDetail(null);
    setPersonDetailError('');
    setPersonDetailLoading(true);

    try {
      const detail = await certificationHierarchyRepository.fetchPersonSummary(
        runId,
        node.key,
        personId,
      );
      setPersonDetail(detail);
    } catch (reason) {
      setPersonDetailError(
        reason instanceof Error ? reason.message : 'No se pudo cargar el detalle de la Identidad.',
      );
    } finally {
      setPersonDetailLoading(false);
    }
  }

  async function closePersonDetail() {
    if (beforeClose.current && !await beforeClose.current()) return;
    setSelectedPersonNode(null);
    setPersonDetail(null);
    setPersonDetailError('');
  }

  return (
    <section className="flex h-full min-h-0 w-full flex-1 flex-col gap-4 overflow-hidden p-0">
      {/* TODO: Una búsqueda unificada deberá diseñarse posteriormente (selector de persona, filtro por acceso/rol laboral y navegación coordinada con el resultado nominal). */}

      {/* Árbol jerárquico adaptado a filas planas con DataTable */}
      <CertificationHierarchyTreeTable
        engine={engine}
        onOpenPerson={openPersonDetail}
        loadingPolicy={loadingPolicy}
      />

      {/* Cuentas huérfanas bajo demanda */}
      {SHOW_ORPHAN_REFERENCES && <CertificationHierarchyOrphans engine={engine} />}

      {/* Drawer lateral de Persona */}
      {selectedPersonNode && (
        <CertificationHierarchyPersonDrawer
          node={selectedPersonNode}
          ianaTimeZone={ianaTimeZone}
          detail={personDetail}
          loading={personDetailLoading}
          error={personDetailError}
          onRetry={() => void openPersonDetail(selectedPersonNode)}
          onClose={closePersonDetail}
          onBeforeCloseChange={registerBeforeClose}
        />
      )}
    </section>
  );
}
