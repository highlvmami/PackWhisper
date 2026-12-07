// Thin REST client. Authentication is the HttpOnly session cookie set by the launch URL,
// so requests only work from the window that opened the app (see AccessTokenMiddleware).
import type {
  ApiErrorBody, AppInfo, AppSettings, ConnectionInfo, NetEventDto, CaptureInterface, NpcapStatus, PacketDetail, PacketRow, PluginEntry, SessionStatus, UpdateStatus,
} from './types';

export class ApiError extends Error {
  constructor(public readonly status: number, public readonly body: ApiErrorBody) {
    super(body.code);
  }
}

async function request<T>(method: string, url: string, body?: unknown): Promise<T> {
  let response: Response;
  try {
    response = await fetch(url, {
      method,
      credentials: 'same-origin',
      headers: body === undefined ? undefined : { 'Content-Type': 'application/json' },
      body: body === undefined ? undefined : JSON.stringify(body),
    });
  } catch {
    throw new ApiError(0, { code: 'errors.network' });
  }
  if (!response.ok) {
    let parsed: ApiErrorBody = { code: 'errors.generic' };
    try {
      parsed = (await response.json()) as ApiErrorBody;
    } catch {
      /* not JSON */
    }
    throw new ApiError(response.status, parsed);
  }
  const text = await response.text();
  return (text ? JSON.parse(text) : undefined) as T;
}

export const api = {
  app: () => request<AppInfo>('GET', '/api/app'),
  npcap: () => request<NpcapStatus>('GET', '/api/npcap'),
  interfaces: () => request<CaptureInterface[]>('GET', '/api/interfaces'),
  startLive: (interfaceId: string) => request<SessionStatus>('POST', '/api/capture/live', { interfaceId }),
  pause: () => request<SessionStatus>('POST', '/api/capture/pause'),
  resume: () => request<SessionStatus>('POST', '/api/capture/resume'),
  stop: () => request<SessionStatus>('POST', '/api/capture/stop'),
  session: () => request<SessionStatus>('GET', '/api/session'),
  packets: (from: number, count: number) => request<PacketRow[]>('GET', `/api/packets?from=${from}&count=${count}`),
  packet: (n: number) => request<PacketDetail>('GET', `/api/packets/${n}`),
  connections: () => request<ConnectionInfo[]>('GET', '/api/connections'),
  events: (connection: string, from = 0, count = 10_000) =>
    request<NetEventDto[]>('GET', `/api/events?from=${from}&count=${count}&connection=${encodeURIComponent(connection)}`),
  settings: () => request<AppSettings>('GET', '/api/settings'),
  saveSettings: (s: AppSettings) => request<AppSettings>('PUT', '/api/settings', s),
  resetSettings: () => request<AppSettings>('POST', '/api/settings/reset'),
  profiles: () => request<{ active: string; profiles: string[] }>('GET', '/api/settings/profiles'),
  plugins: () => request<PluginEntry[]>('GET', '/api/plugins'),
  update: () => request<UpdateStatus>('GET', '/api/update'),
  checkUpdate: () => request<UpdateStatus>('POST', '/api/update/check'),
  skipUpdate: () => request<UpdateStatus>('POST', '/api/update/skip'),
  installUpdate: () => request<void>('POST', '/api/update/install'),
  acknowledgeUpdate: () => request<UpdateStatus>('POST', '/api/update/acknowledge'),
  restartAsAdmin: () => request<void>('POST', '/api/system/restart-admin'),
  openExternal: (url: string) => request<void>('POST', '/api/system/open-external', { url }),
};

/**
 * Streams a capture file to the server (A2). The server parses it on the fly and never
 * stores it. Returns an abort function; `onUploadProgress` reports bytes sent (0..1).
 */
export function uploadCaptureFile(
  file: File,
  onUploadProgress: (fraction: number) => void,
): { done: Promise<SessionStatus>; abort: () => void } {
  const xhr = new XMLHttpRequest();
  const done = new Promise<SessionStatus>((resolve, reject) => {
    xhr.open('POST', `/api/capture/file?name=${encodeURIComponent(file.name)}`);
    xhr.withCredentials = true;
    xhr.setRequestHeader('Content-Type', 'application/octet-stream');
    xhr.upload.onprogress = (e) => {
      if (e.lengthComputable) onUploadProgress(e.loaded / e.total);
    };
    xhr.onload = () => {
      let body: unknown;
      try {
        body = JSON.parse(xhr.responseText);
      } catch {
        body = { code: 'errors.generic' };
      }
      if (xhr.status >= 200 && xhr.status < 300) resolve(body as SessionStatus);
      else reject(new ApiError(xhr.status, body as ApiErrorBody));
    };
    xhr.onerror = () => reject(new ApiError(0, { code: 'errors.network' }));
    xhr.onabort = () => reject(new ApiError(499, { code: 'file.cancelled' }));
    xhr.send(file);
  });
  return { done, abort: () => xhr.abort() };
}
