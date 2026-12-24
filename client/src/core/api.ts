export class ApiError extends Error {
  constructor(readonly code: string, message: string, readonly status: number) { super(message); }
}

let csrf = '';
/** True when this server asks newcomers for a registration code. */
export let needsCode = false;
export async function refreshSession(): Promise<string | null> {
  const s = await get<{ name: string | null; csrf: string; needsCode: boolean }>('/api/session');
  csrf = s.csrf;
  needsCode = s.needsCode;
  return s.name ?? null;
}

async function call<T>(method: string, path: string, body?: unknown): Promise<T> {
  let res: Response;
  try {
    res = await fetch(path, {
      method, credentials: 'same-origin', signal: AbortSignal.timeout(20_000),
      headers: method === 'GET' ? {} : { 'X-Farwake-Csrf': csrf, 'Content-Type': 'application/json' },
      body: body === undefined ? undefined : JSON.stringify(body),
    });
  } catch { throw new ApiError('offline', 'The server did not answer. Check your connection.', 0); }
  const data = res.headers.get('content-type')?.includes('json') ? await res.json() : null;
  if (!res.ok) throw new ApiError(data?.code ?? 'http', data?.message ?? `The server answered ${res.status}.`, res.status);
  return data as T;
}

export const get = <T>(path: string) => call<T>('GET', path);
export const post = <T>(path: string, body: unknown = {}) => call<T>('POST', path, body);
export const del = <T>(path: string) => call<T>('DELETE', path);
