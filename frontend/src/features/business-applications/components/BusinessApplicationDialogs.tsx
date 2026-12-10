import { lazy, Suspense } from 'react';
import { DetailPanel } from '@/shared/ui/SplitLayout/DetailPanel';
import { SplitLayoutContext } from '@/shared/ui/SplitLayout/SplitLayoutContext';
import { ConfirmModal } from './ApplicationActionDialogs';
import { useBusinessApplications } from '../context/BusinessApplicationsContext';
import { valueOf } from '../domain/businessApplicationModel';

const FunctionalAccessCatalogPage = lazy(() => import('@/features/functional-access/pages/FunctionalAccessCatalogPage')
  .then(module => ({ default: module.FunctionalAccessCatalogPage })));

export function BusinessApplicationDialogs() {
  const {
    detail,
    appDraft,
    technicalDrafts,
    technicalAccessDefinition,
    closeTechnicalAccess,
    reloadAfterTechnicalAccessSave,
    confirm,
    setConfirm,
  } = useBusinessApplications();
  return (
    <>
      {(detail || appDraft) && technicalAccessDefinition && <SplitLayoutContext.Provider value={null}>
        <Suspense fallback={<DetailPanel.Loading message="Cargando definición..." />}><FunctionalAccessCatalogPage
          initialView={technicalAccessDefinition.kind}
          definition={{
            id: technicalAccessDefinition.id,
            application: technicalDrafts.session(technicalAccessDefinition.kind, technicalAccessDefinition.id)?.application
              ?? { id: String(detail!.application.id), name: valueOf(detail!.application, 'name'), code: valueOf(detail!.application, 'code') },
            draftSession: technicalDrafts.session(technicalAccessDefinition.kind, technicalAccessDefinition.id),
            onClose: closeTechnicalAccess,
            onSaved: reloadAfterTechnicalAccessSave,
          }}
        /></Suspense>
      </SplitLayoutContext.Provider>}
      {confirm && <ConfirmModal state={confirm} onClose={() => setConfirm(null)} />}
    </>
  );
}
