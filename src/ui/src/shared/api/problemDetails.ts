export const problemDetailsContentType = "application/problem+json";

export type ProblemDetails = {
  type?: string | null;
  title?: string | null;
  status?: number | null;
  detail?: string | null;
  instance?: string | null;
  code?: string;
  errors?: Record<string, string[]>;
  [key: string]: unknown;
};
