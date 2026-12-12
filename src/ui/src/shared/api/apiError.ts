import axios, { type AxiosResponse } from "axios";
import { problemDetailsContentType, type ProblemDetails } from "./problemDetails";

export class ApiError extends Error {
  readonly status?: number;
  readonly code?: string;
  readonly problem?: ProblemDetails;

  constructor(
    message: string,
    status?: number,
    code?: string,
    problem?: ProblemDetails,
  ) {
    super(message);
    this.name = "ApiError";
    this.status = status;
    this.code = code;
    this.problem = problem;
  }
}

export function toApiError(error: unknown): ApiError {
  if (error instanceof ApiError) {
    return error;
  }

  if (axios.isAxiosError<unknown>(error)) {
    if (error.code === "ERR_CANCELED" || axios.isCancel(error)) {
      return new ApiError("Запрос отменен", undefined, "RequestCanceled");
    }

    const problem = readProblemDetails(error.response);
    const code = readProblemText(problem?.code);
    const message = error.code === "ECONNABORTED"
      ? "Превышено время ожидания, попробуйте позже"
      : readProblemText(problem?.detail) ??
        readProblemText(problem?.title) ??
        error.message;

    return new ApiError(message, error.response?.status, code, problem);
  }

  if (error instanceof Error) {
    return new ApiError(error.message);
  }

  return new ApiError("Произошла ошибка, попробуйте позже");
}

export function matchesApiError(
  error: unknown,
  status: number,
  code: string,
): boolean {
  const apiError = toApiError(error);
  return apiError.status === status && apiError.code === code;
}

export function isApiRequestCanceled(error: unknown): boolean {
  return toApiError(error).code === "RequestCanceled";
}

function readProblemDetails(
  response?: AxiosResponse<unknown>,
): ProblemDetails | undefined {
  const contentType: unknown = response?.headers["content-type"];
  if (
    typeof contentType !== "string" ||
    contentType.split(";", 1)[0].trim().toLowerCase() !== problemDetailsContentType
  ) {
    return undefined;
  }

  const data = response?.data;
  if (typeof data !== "object" || data === null || Array.isArray(data)) {
    return undefined;
  }

  return data as ProblemDetails;
}

function readProblemText(value: unknown): string | undefined {
  return typeof value === "string" && value.trim() ? value : undefined;
}
