import type { GovernedUpdateReceipt } from "@/shared/api/governedUpdate";
import { api } from "../../../services/api";
import type { LogicalAccountRequirementPreview } from '@/shared/governed-operations/approvalPreview';
import type { Person } from '../domain/types/personTypes';
import type { CreateIntegralPersonRequest } from '../form/domain/personFormTypes';

export const previewIntegralPersonAccounts = (payload: CreateIntegralPersonRequest) =>
  api.post<LogicalAccountRequirementPreview[]>('/api/persons/integral/accountpreview', payload, { query: true });

export const createIntegralPerson = (payload: CreateIntegralPersonRequest) =>
  api.post<Person | GovernedUpdateReceipt>("/api/persons/integral", payload);
