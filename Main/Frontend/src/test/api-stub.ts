import { AxiosError, type AxiosAdapter, type InternalAxiosRequestConfig } from 'axios'
import { apiClient } from '../api/client'

export interface StubReply { status?: number; data?: unknown; networkError?: boolean }

/** Answers the app's API calls in a test. Returns the calls made and a function that removes the stub. */
export function stubApi(handler: (request: InternalAxiosRequestConfig) => StubReply | Promise<StubReply>) {
  const calls: Array<{ url: string; body: unknown; authorization: unknown; headers: InternalAxiosRequestConfig['headers'] }> = []
  const original = apiClient.defaults.adapter
  const adapter: AxiosAdapter = async (config) => {
    calls.push({
      url: config.url ?? '',
      body: typeof config.data === 'string' ? JSON.parse(config.data) : config.data,
      authorization: config.headers.get('Authorization'),
      headers: config.headers,
    })
    const { status = 200, data, networkError } = await handler(config)
    if (networkError) throw new AxiosError('Network Error', 'ERR_NETWORK', config)
    const response = { status, data, statusText: '', headers: {}, config }
    if (status >= 400) throw new AxiosError('Request failed', 'ERR_BAD_REQUEST', config, undefined, response)
    return response
  }
  apiClient.defaults.adapter = adapter
  return { calls, restore: () => { apiClient.defaults.adapter = original } }
}

export function sessionReply(token = 'access-1', lifetimeMs = 30 * 60_000) {
  return {
    accessToken: token, tokenType: 'Bearer', expiresAt: new Date(Date.now() + lifetimeMs).toISOString(),
    user: { id: 5, fullName: 'Chanda Mwale', email: 'chanda@example.invalid', isPlatformAdmin: false, mustChangePassword: false },
  }
}
