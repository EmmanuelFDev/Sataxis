export class FormSubmissionError extends Error {
  readonly fieldErrors: Record<string, string>;

  constructor(message: string, fieldErrors: Record<string, string>) {
    super(message);
    this.name = 'FormSubmissionError';
    this.fieldErrors = fieldErrors;
  }
}

export function submissionFieldErrors(error: unknown): Record<string, string> | null {
  return error instanceof FormSubmissionError ? error.fieldErrors : null;
}
