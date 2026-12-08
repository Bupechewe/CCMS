import axios from 'axios'

/** The parts of the API's error body that screens act on. */
export interface ApiErrorBody {
  code?: string
  message?: string
  errors?: Record<string, string[]>
}

export function apiError(error: unknown): (ApiErrorBody & { status?: number }) | undefined {
  if (!axios.isAxiosError(error)) return undefined
  const data = error.response?.data as ApiErrorBody | undefined
  return { code: data?.code, message: data?.message, errors: data?.errors, status: error.response?.status }
}

/** The server's own explanation for a refusal it can explain, or a general one. */
export function refusalMessage(error: unknown, fallback: string): string {
  const failure = apiError(error)
  if (!failure) return fallback
  if (failure.status === undefined) return 'We could not reach the server. Check your connection and try again.'
  if (failure.status === 429) return 'Too many attempts. Wait a minute and try again.'
  if (failure.status >= 500) return 'The server had a problem. Try again in a moment.'
  const fieldErrors = Object.values(failure.errors ?? {}).flat()
  return fieldErrors.length ? fieldErrors.join(' ') : failure.message ?? fallback
}
