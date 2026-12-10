import { useQuery } from '@tanstack/react-query';
import { api } from '@/services/api';
import { DOMAIN_QUERIES } from '@/shared/constants/queryKeys';

export const PERSON_FUNCTION_POLICY_KEY = 'AllowMultipleSimultaneousPersonFunctions';

export interface PersonFunctionPolicy {
  allowMultipleSimultaneousPersonFunctions: boolean;
}

export interface PersonFunctionPolicyPreview {
  totalConflicts: number;
  messages: string[];
}

export interface PersonFunctionDraft {
  entityType: 'AgileTribe' | 'AgileSquad' | 'AgileChapter' | 'AgileGuild' | 'OrganizationUnit' | 'TechnicalPlatform' | 'BusinessApplication';
  entityId?: string | null;
  parentId?: string | null;
  functions: Record<string, string | null | undefined>;
  validFrom?: string | null;
  validTo?: string | null;
  status?: string;
}

export class PersonFunctionPolicyConflictError extends Error {
  readonly messages: string[];

  constructor(messages: string[]) {
    super(messages.join('\n'));
    this.name = 'PersonFunctionPolicyConflictError';
    this.messages = messages;
  }
}

export function usePersonFunctionPolicy(enabled = true) {
  return useQuery({
    queryKey: DOMAIN_QUERIES.personFunctionPolicies.keys.item,
    queryFn: ({ signal }) => api.raw<PersonFunctionPolicy>('/api/personfunctionpolicies', { signal }),
    ...DOMAIN_QUERIES.personFunctionPolicies.item,
    // La política se mantiene actualizada por invalidaciones de dominio; recuperar
    // el foco de la ventana no debe duplicar la consulta.
    refetchInterval: 15_000,
    refetchOnWindowFocus: false,
    enabled,
  });
}

/** Consulta preventiva. El servidor vuelve a validar al confirmar la transacción. */
export async function validatePersonFunctionDraft(draft: PersonFunctionDraft) {
  const result = await api.post<PersonFunctionPolicyPreview>('/api/personfunctionpolicies/draftpreview', draft, { query: true });
  if (result.totalConflicts > 0) throw new PersonFunctionPolicyConflictError(result.messages);
}
