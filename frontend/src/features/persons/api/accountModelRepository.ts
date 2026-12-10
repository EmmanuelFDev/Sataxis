import { api } from '@/services/api';
import type { EntityId } from '@/shared/entityId';
import type { ApprovalPreview } from '@/shared/governed-operations/approvalPreview';
import type { AccountModelSaveResponse, SaveAccountModelRequest } from '../accounts/domain/accountModelTypes';

export const saveAccountModel = (personId: EntityId, accountId: EntityId, request: SaveAccountModelRequest) =>
  api.raw<AccountModelSaveResponse>(`/api/persons/${personId}/applicationconnectoraccountrecipients/accounts/${accountId}/model`, {
    method: 'PUT', body: JSON.stringify(request),
  });

export const previewAccountModelApprovals = (personId: EntityId, accountId: EntityId, request: SaveAccountModelRequest) =>
  api.post<ApprovalPreview>(`/api/persons/${personId}/applicationconnectoraccountrecipients/accounts/${accountId}/model/approval-preview`, request, { query: true });
