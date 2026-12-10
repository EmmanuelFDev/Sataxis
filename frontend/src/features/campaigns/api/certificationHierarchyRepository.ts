import { api } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import type {
  CertificationHierarchyNodePage,
  CertificationItemAnnotation,
  CertificationOrphanAccountPage,
  ICertificationHierarchyDataSource,
} from '../domain/certificationHierarchy.types';
import type { CertificationPersonReadSummary } from '../domain/certificationPersonRead.types';
import { certificationPersonReadRepository } from './certificationPersonReadRepository';

export class CertificationHierarchyRepository implements ICertificationHierarchyDataSource {
  async fetchNodePage(
    runId: string,
    parentKey: string,
    page: number,
    pageSize: number,
    signal?: AbortSignal,
    applicationKey?: string,
  ): Promise<CertificationHierarchyNodePage> {
    const query = new URLSearchParams({
      page: String(page),
      pageSize: String(pageSize),
    });
    if (parentKey) {
      query.set('parentKey', parentKey);
    }
    if (applicationKey) query.set('applicationKey', applicationKey);
    return api.raw<CertificationHierarchyNodePage>(
      `/api/certificationcampaigns/runs/${encodeURIComponent(runId)}/hierarchy?${query}`,
      { signal, timeoutMs: 180_000 },
    );
  }

  async fetchOrphanAccounts(
    runId: string,
    page: number,
    pageSize: number,
    sortBy?: string | null,
    sortDir?: string | null,
    signal?: AbortSignal,
  ): Promise<CertificationOrphanAccountPage> {
    const query = new URLSearchParams({
      page: String(page),
      pageSize: String(pageSize),
    });
    if (sortBy) query.set('sortBy', sortBy);
    if (sortDir) query.set('sortDir', sortDir);

    return api.raw<CertificationOrphanAccountPage>(
      `/api/certificationcampaigns/runs/${encodeURIComponent(runId)}/hierarchy/orphanaccounts?${query}`,
      { signal },
    );
  }

  async fetchPersonSummary(
    runId: string,
    nodeKey: string,
    personPublicId: EntityId,
    signal?: AbortSignal,
  ): Promise<CertificationPersonReadSummary> {
    return certificationPersonReadRepository.summary({ runId, personId: personPublicId, nodeKey }, signal);
  }

  async fetchAnnotations(
    runId: string,
    itemId: string,
    signal?: AbortSignal,
  ): Promise<CertificationItemAnnotation[]> {
    return api.raw<CertificationItemAnnotation[]>(
      `/api/certificationcampaigns/runs/${encodeURIComponent(runId)}/items/${encodeURIComponent(itemId)}/annotations`,
      { signal },
    );
  }

  async createAnnotation(
    runId: string,
    itemId: string,
    comment: string,
    file?: File | null,
    signal?: AbortSignal,
  ): Promise<CertificationItemAnnotation> {
    const formData = new FormData();
    formData.append('comment', comment);
    if (file) {
      formData.append('file', file, file.name);
    }
    return api.raw<CertificationItemAnnotation>(
      `/api/certificationcampaigns/runs/${encodeURIComponent(runId)}/items/${encodeURIComponent(itemId)}/annotations`,
      {
        method: 'POST',
        body: formData,
        signal,
      },
    );
  }

  async downloadAttachment(
    runId: string,
    itemId: string,
    annotationNumber: number,
    _signal?: AbortSignal,
  ): Promise<{ blob: Blob; fileName?: string }> {
    return api.download(
      `/api/certificationcampaigns/runs/${encodeURIComponent(runId)}/items/${encodeURIComponent(itemId)}/annotations/${annotationNumber}/attachment`,
    );
  }
}

export const certificationHierarchyRepository = new CertificationHierarchyRepository();
