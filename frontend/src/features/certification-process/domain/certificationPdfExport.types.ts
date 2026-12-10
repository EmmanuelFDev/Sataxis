import { z } from 'zod';

export const certificationPdfSectionsSchema = z.object({
  summary: z.boolean(),
  results: z.boolean(),
  deviations: z.boolean(),
  externalAccounts: z.boolean(),
  timeline: z.boolean(),
  evidence: z.boolean(),
  personDetails: z.boolean(),
});
export type CertificationPdfSections = z.infer<typeof certificationPdfSectionsSchema>;

export const DEFAULT_CERTIFICATION_PDF_SECTIONS: CertificationPdfSections = {
  summary: true, results: true, deviations: true, externalAccounts: true,
  timeline: true, evidence: true, personDetails: true,
};

export const CERTIFICATION_PDF_SECTION_OPTIONS = [
  { key: 'summary', label: 'Resumen' },
  { key: 'results', label: 'Resultados' },
  { key: 'deviations', label: 'Desvíos' },
  { key: 'externalAccounts', label: 'Cuentas y accesos externos' },
  { key: 'timeline', label: 'Línea de tiempo' },
  { key: 'evidence', label: 'Evidencia' },
  { key: 'personDetails', label: 'Anexo por Identidad' },
] as const satisfies readonly { key: keyof CertificationPdfSections; label: string }[];

export const certificationPdfExportRequestSchema = z.object({
  requestId: z.string().min(1),
  sections: certificationPdfSectionsSchema,
});
export type CertificationPdfExportRequest = z.infer<typeof certificationPdfExportRequestSchema>;
