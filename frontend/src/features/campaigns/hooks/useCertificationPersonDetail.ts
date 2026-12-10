import { useCallback, useEffect, useRef, useState } from 'react';
import { getApiErrorDisplayMessage } from '@/services/api';
import type { CertificationPersonResult } from '../domain/campaignTypes';
import type { CertificationPersonReadSummary } from '../domain/certificationPersonRead.types';
import { certificationPersonReadRepository } from '../api/certificationPersonReadRepository';

export function useCertificationPersonDetail(runId: string) {
  const [selectedPerson, setSelectedPerson] = useState<CertificationPersonResult | null>(null);
  const [detail, setDetail] = useState<CertificationPersonReadSummary | null>(null);
  const [detailLoading, setDetailLoading] = useState(false);
  const [detailError, setDetailError] = useState('');
  const detailRequestRef = useRef<AbortController | null>(null);
  const detailBeforeClose = useRef<(() => Promise<boolean>) | null>(null);

  const registerDetailBeforeClose = useCallback((guard: (() => Promise<boolean>) | null) => {
    detailBeforeClose.current = guard;
  }, []);

  useEffect(() => {
    detailRequestRef.current?.abort();
    detailRequestRef.current = null;
    setSelectedPerson(null);
    setDetail(null);
    setDetailError('');
    setDetailLoading(false);
  }, [runId]);

  useEffect(() => () => detailRequestRef.current?.abort(), []);

  const loadDetail = useCallback(async (person: CertificationPersonResult) => {
    if (detailBeforeClose.current && !await detailBeforeClose.current()) return;
    detailRequestRef.current?.abort();
    const controller = new AbortController();
    detailRequestRef.current = controller;
    setSelectedPerson(person);
    setDetail(null);
    setDetailError('');
    setDetailLoading(true);

    try {
      const value = await certificationPersonReadRepository.summary(
        { runId, personId: person.person.personPublicId },
        controller.signal,
      );
      if (!controller.signal.aborted) setDetail(value);
    } catch (reason) {
      if (!controller.signal.aborted) setDetailError(getApiErrorDisplayMessage(reason));
    } finally {
      if (!controller.signal.aborted) setDetailLoading(false);
    }
  }, [runId]);

  const closeDetail = useCallback(async () => {
    if (detailBeforeClose.current && !await detailBeforeClose.current()) return;
    detailRequestRef.current?.abort();
    detailRequestRef.current = null;
    setSelectedPerson(null);
    setDetail(null);
    setDetailError('');
    setDetailLoading(false);
  }, []);

  const retryDetail = useCallback(() => {
    if (selectedPerson) void loadDetail(selectedPerson);
  }, [loadDetail, selectedPerson]);

  return {
    selectedPerson,
    detail,
    detailLoading,
    detailError,
    loadDetail,
    closeDetail,
    retryDetail,
    registerDetailBeforeClose,
  };
}
