// Thin REST client. Authentication is the HttpOnly session cookie set by the launch URL,
// so requests only work from the window that opened the app (see AccessTokenMiddleware).
import type { FolderResult } from './folderSummary';
import type { HealthRecord } from './healthHistory';
import type {
  ApiErrorBody, AppInfo, AppSettings, AppSocketsInfo, Bookmark, CaptureFilterCheck, CaptureFilterPreset, ConnectionInfo, NetEventDto, CaptureInterface, NpcapStatus, PacketDetail, PacketRow, PluginEntry, SessionStatus, UpdateStatus,
} from './types';
import type { ThroughputData } from './chartData';
import type { ProtocolShare } from './views/chartsView';
import type { GeoMapData } from './views/mapView';
import type * as A from './analysisTypes';
import type * as L from './labTypes';
import type * as X from './labExtraTypes';
import type * as T from './toolsTypes';
import type * as N from './learnTypes';

export class ApiError extends Error {
  constructor(public readonly status: number, public readonly body: ApiErrorBody) {
    super(body.code);
  }
}

async function request<T>(method: string, url: string, body?: unknown, plainText?: string): Promise<T> {
  let response: Response;
  try {
    response = await fetch(url, {
      method,
      credentials: 'same-origin',
      headers: plainText !== undefined ? { 'Content-Type': 'text/plain' } : body === undefined ? undefined : { 'Content-Type': 'application/json' },
      body: plainText !== undefined ? plainText : body === undefined ? undefined : JSON.stringify(body),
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
  healthHistory: () => request<HealthRecord[]>('GET', '/api/health/history'),
  clearHealthHistory: () => request<void>('DELETE', '/api/health/history'),
  // M3: what an anonymised export would change.
  anonymizePreview: (body: unknown) => request<AnonymizePreview>('POST', '/api/export/anonymized/preview', body),
  // P10: values of protocol fields (e.g. ip.ttl) for the given packets.
  fields: (numbers: readonly number[], keys: readonly string[]) =>
    request<Record<string, Record<string, string>>>('GET', `/api/packets/fields?numbers=${numbers.join(',')}&keys=${keys.map(encodeURIComponent).join(',')}`),
  // Stage 7 charts and map.
  throughput: (connection: string | null) => request<ThroughputData>('GET', `/api/charts/throughput${connection ? `?connection=${encodeURIComponent(connection)}` : ''}`),
  protocols: () => request<ProtocolShare[]>('GET', '/api/charts/protocols'),
  geoMap: () => request<GeoMapData>('GET', '/api/geo/map'),
  // Stage 8: analyses (F, N) and statistics (P6-P8).
  talk: () => request<A.AppTalk[]>('GET', '/api/analysis/talk'),
  appUsage: (from?: number) => request<A.AppUsage[]>('GET', `/api/analysis/apps${from ? `?from=${from}` : ''}`),
  findings: (t?: Partial<A.Thresholds>) => request<A.FindingsResult>('GET', `/api/analysis/findings${t ? '?' + new URLSearchParams(Object.entries({
    scanPorts: t.portScanPorts, scanSeconds: t.portScanWindowSeconds, failed: t.failedConnections, nameLength: t.longNameLength, entropy: t.randomNameEntropy,
  }).filter(([, v]) => v !== undefined).map(([k, v]) => [k, String(v)])).toString() : ''}`),
  plaintext: () => request<A.PlaintextWarning[]>('GET', '/api/analysis/plaintext'),
  dnsHistory: (search: string, app: string) => request<A.DnsHistoryEntry[]>('GET', `/api/analysis/dns?search=${encodeURIComponent(search)}${app ? `&app=${encodeURIComponent(app)}` : ''}`),
  sites: () => request<string[]>('GET', '/api/analysis/sites'),
  waterfall: (site: string) => request<A.WaterfallResult>('GET', `/api/analysis/waterfall?site=${encodeURIComponent(site)}`),
  quality: (connection: string | null) => request<A.QualityResult>('GET', `/api/analysis/quality${connection ? `?connection=${encodeURIComponent(connection)}` : ''}`),
  trackers: () => request<A.TrackerResult>('GET', '/api/analysis/trackers'),
  summary: (label: string) => request<A.CaptureSummary>('GET', `/api/analysis/summary?label=${encodeURIComponent(label)}`),
  compare: (a: A.CaptureSummary, b: A.CaptureSummary) => request<A.Comparison>('POST', '/api/analysis/compare', { a, b }),
  expert: (severity?: string) => request<A.ExpertReport>('GET', `/api/analysis/expert${severity ? `?severity=${severity}` : ''}`),
  stats: <T>(kind: string) => request<T>('GET', `/api/analysis/stats/${kind}`),
  privacyHistory: () => request<import('./views/analysisPrivacy').PrivacyRecord[]>('GET', '/api/privacy/history'),
  clearPrivacyHistory: () => request<void>('DELETE', '/api/privacy/history'),
  story: () => request<A.StoryResult>('GET', '/api/analysis/story'),
  timeline: (buckets = 60) => request<A.TimelineResult>('GET', `/api/analysis/timeline?buckets=${buckets}`),
  latency: () => request<A.AppLatencyResult>('GET', '/api/analysis/latency'),
  tcpDiagnosis: () => request<A.TcpDiagnosisRow[]>('GET', '/api/analysis/tcp'),
  tlsReport: () => request<A.TlsReportResult>('GET', '/api/analysis/tls'),
  dnsReport: () => request<A.DnsReportResult>('GET', '/api/analysis/dnsreport'),
  voip: () => request<A.RtpStream[]>('GET', '/api/analysis/voip'),
  files: () => request<A.ExtractedFile[]>('GET', '/api/analysis/files'),
  followStream: (connection: string, decrypt = false) => request<A.FollowedStream>('GET', `/api/analysis/stream?connection=${encodeURIComponent(connection)}${decrypt ? '&decrypt=true' : ''}`),
  tlsKeys: () => request<{ secrets: number }>('GET', '/api/analysis/tls/keys'),
  loadTlsKeys: (text: string) => request<{ secrets: number }>('POST', '/api/analysis/tls/keys', undefined, text),
  clearTlsKeys: () => request<{ secrets: number }>('DELETE', '/api/analysis/tls/keys'),
  // Stage 9: laboratory (simulations only; nothing here touches captured data).
  simPresets: () => request<L.Preset[]>('GET', '/api/sim/presets'),
  simTcpRun: (params: L.TcpParams, algorithm: L.TcpAlgorithm) => request<L.TcpResult>('POST', '/api/sim/tcp/run', { params, algorithm }),
  simTcpRace: (params: L.TcpParams) => request<L.TcpResult[]>('POST', '/api/sim/tcp/race', { params }),
  simArqRun: (params: L.ArqParams, protocol: L.ArqProtocol) => request<L.ArqResult>('POST', '/api/sim/arq/run', { params, protocol }),
  simArqCompare: (params: L.ArqParams) => request<L.ArqResult[]>('POST', '/api/sim/arq/compare', { params }),
  simRouting: (params: X.RoutingParams) => request<X.RoutingResult>('POST', '/api/sim/routing/run', { params }),
  simNat: (params: X.NatParams) => request<X.NatResult>('POST', '/api/sim/nat/run', { params }),
  simSwitch: (params: X.SwitchParams) => request<X.SwitchResult>('POST', '/api/sim/switch/run', { params }),
  simMac: (params: X.MacParams) => request<X.MacResult>('POST', '/api/sim/mac/run', { params }),
  simDns: (params: X.DnsCacheParams) => request<X.DnsCacheResult>('POST', '/api/sim/dns/run', { params }),
  simHttp: (params: X.HttpParams) => request<X.HttpResult[]>('POST', '/api/sim/http/race', { params }),
  /** The file text goes over as it is; the server checks it and answers with the normalized scenario. */
  async simOpenScenario(text: string): Promise<L.Scenario> {
    let response: Response;
    try {
      response = await fetch('/api/sim/scenario/open', { method: 'POST', credentials: 'same-origin', headers: { 'Content-Type': 'application/json' }, body: text });
    } catch {
      throw new ApiError(0, { code: 'errors.network' });
    }
    if (!response.ok) {
      const body = (await response.json().catch(() => null)) as ApiErrorBody | null;
      throw new ApiError(response.status, body ?? { code: 'lab.errors.notScenario' });
    }
    return (await response.json()) as L.Scenario;
  },
  // P16: open a capture by path (recent files, command line, native picker).
  openPath: (path: string) => request<SessionStatus>('POST', '/api/capture/open-path', { path }),
  pickFile: () => request<{ path: string } | undefined>('POST', '/api/system/pick-file'),
  startupFile: () => request<{ path: string } | undefined>('POST', '/api/startup-file'),
  clearRecentFiles: () => request<AppSettings>('POST', '/api/recent-files/clear'),
  npcap: () => request<NpcapStatus>('GET', '/api/npcap'),
  interfaces: () => request<CaptureInterface[]>('GET', '/api/interfaces'),
  startLive: (interfaceId: string, filter: string | null) => request<SessionStatus>('POST', '/api/capture/live', { interfaceId, filter }),
  captureFilters: () => request<{ presets: CaptureFilterPreset[]; appsSupported: boolean }>('GET', '/api/capture/filters'),
  checkCaptureFilter: (expression: string) => request<CaptureFilterCheck>('POST', '/api/capture/filters/check', { expression }),
  appCaptureFilter: (name: string) => request<{ expression: string; tcpPorts: number; udpPorts: number }>('POST', '/api/capture/filters/app', { name }),
  apps: () => request<AppSocketsInfo[]>('GET', '/api/apps'),
  folderSummary: (path: string, recursive: boolean) => request<FolderResult>('POST', '/api/folder/summary', { path, recursive }),
  bookmarks: () => request<Bookmark[]>('GET', '/api/bookmarks'),
  setBookmark: (kind: Bookmark['kind'], target: string, note: string) => request<Bookmark>('PUT', '/api/bookmarks', { kind, target, note }),
  removeBookmark: (id: string) => request<void>('DELETE', `/api/bookmarks/${id}`),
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
  demos: () => request<string[]>('GET', '/api/demo'),
  openDemo: (id: string) => request<SessionStatus>('POST', '/api/demo/open', { id }),
  builtInProfiles: () => request<string[]>('GET', '/api/settings/profiles/builtin'),
  activateProfile: (name: string) => request<AppSettings>('POST', '/api/settings/profiles/activate', { name }),
  createProfile: (name: string, from: string) => request<{ name: string; profiles: string[] }>('POST', '/api/settings/profiles', { name, from }),
  deleteProfile: (name: string) => request<{ active: string; profiles: string[] }>('DELETE', `/api/settings/profiles/${encodeURIComponent(name)}`),
  exportProfile: () => request<unknown>('GET', '/api/settings/profiles/export'),
  importProfile: (file: unknown) => request<{ name: string; profiles: string[] }>('POST', '/api/settings/profiles/import', { file }),
  plugins: () => request<PluginEntry[]>('GET', '/api/plugins'),
  update: () => request<UpdateStatus>('GET', '/api/update'),
  checkUpdate: () => request<UpdateStatus>('POST', '/api/update/check'),
  skipUpdate: () => request<UpdateStatus>('POST', '/api/update/skip'),
  installUpdate: () => request<void>('POST', '/api/update/install'),
  acknowledgeUpdate: () => request<UpdateStatus>('POST', '/api/update/acknowledge'),
  restartAsAdmin: () => request<void>('POST', '/api/system/restart-admin'),
  openExternal: (url: string) => request<void>('POST', '/api/system/open-external', { url }),
  // Stage 11: network tools (J1-J6).
  toolsStatus: () => request<T.ToolsStatus>('GET', '/api/tools/status'),
  subnet: (body: { input: string; newPrefix?: number; requests?: { name: string; hosts: number }[] }) => request<T.SubnetResponse>('POST', '/api/tools/subnet', body),
  ipInfo: (input: string) => request<T.IpInfoResult>('POST', '/api/tools/ipinfo', { input }),
  inventoryEdit: (mac: string, name: string, note: string) => request<T.InventoryDevice[]>('PUT', `/api/tools/inventory/${encodeURIComponent(mac)}`, { name, note }),
  inventoryRemove: (mac: string) => request<T.InventoryDevice[]>('DELETE', `/api/tools/inventory/${encodeURIComponent(mac)}`),
  inventoryClear: () => request<T.InventoryDevice[]>('DELETE', '/api/tools/inventory'),
  wifiScan: () => request<T.WifiReport>('GET', '/api/tools/wifi'),
  speedTest: () => request<T.SpeedResult>('POST', '/api/tools/speed', {}),
  ping: (target: string, count: number, intervalMs: number, size: number) => request<T.PingRun>('POST', '/api/tools/ping', { target, count, intervalMs, size }),
  traceroute: (target: string, maxHops: number) => request<T.TraceResponse>('POST', '/api/tools/traceroute', { target, maxHops }),
  dnsResolve: (name: string, type: string) => request<T.DnsTrace>('POST', '/api/tools/dns', { name, type }),
  // Stage 12: lessons, quiz and glossary (E2-E4).
  learnLessons: () => request<N.Lesson[]>('GET', '/api/learn/lessons'),
  learnGlossary: () => request<N.GlossaryTerm[]>('GET', '/api/learn/glossary'),
  learnTopics: () => request<string[]>('GET', '/api/learn/topics'),
  learnQuiz: (count: number, topic: string, capture: boolean) =>
    request<N.QuizQuestion[]>('GET', `/api/learn/quiz?count=${count}&capture=${capture}${topic ? `&topic=${encodeURIComponent(topic)}` : ''}`),
  learnPosition: () => request<N.Position>('GET', '/api/learn/position'),
  learnCheck: (watch: string[], since: number | null, session: string | null, any: boolean) =>
    request<N.StepCheck>('POST', '/api/learn/check', { watch, since, session, any }),
  lanSubnets: () => request<T.LanSubnet[]>('GET', '/api/tools/lan/subnets'),
  lanScan: (network: string | null, consent: boolean) => request<T.LanScan>('POST', '/api/tools/lan/scan', { network, consent }),
};

/**
 * Downloads a file the server builds (export A3, session file G4): fetch → blob → a
 * temporary link. In the app window WebView2 shows its normal "Save as" flow.
 */
export async function download(url: string, body: unknown, fallbackName: string): Promise<string> {
  let response: Response;
  try {
    response = await fetch(url, {
      method: 'POST',
      credentials: 'same-origin',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(body ?? {}),
    });
  } catch {
    throw new ApiError(0, { code: 'errors.network' });
  }
  if (!response.ok) {
    let parsed: ApiErrorBody = { code: 'errors.generic' };
    try { parsed = (await response.json()) as ApiErrorBody; } catch { /* not JSON */ }
    throw new ApiError(response.status, parsed);
  }
  const name = fileNameFrom(response.headers.get('Content-Disposition')) ?? fallbackName;
  const blob = await response.blob();
  const link = document.createElement('a');
  link.href = URL.createObjectURL(blob);
  link.download = name;
  document.body.append(link);
  link.click();
  link.remove();
  setTimeout(() => URL.revokeObjectURL(link.href), 60_000);
  return name;
}

/** filename from `attachment; filename=x.pcapng; filename*=UTF-8''x.pcapng`. */
export function fileNameFrom(header: string | null): string | null {
  if (!header) return null;
  const star = /filename\*=UTF-8''([^;]+)/i.exec(header);
  if (star) return decodeURIComponent(star[1].trim());
  const plain = /filename="?([^";]+)"?/i.exec(header);
  return plain ? plain[1].trim() : null;
}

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

export interface AnonymizePreview {
  packets: number;
  skipped: number;
  ipAddresses: number;
  macAddresses: number;
  dnsNames: number;
  examples: { kind: 'ip' | 'mac' | 'dns'; from: string; to: string }[];
}
