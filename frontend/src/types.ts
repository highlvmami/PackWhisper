import type { ColumnSetting } from './columns';
import type { ColoringRule } from './coloring';
import type { AlertRule } from './alerts';
import type { Layout } from './layout';
// Mirrors the server DTOs (PackWhisper.Server/Api/Dtos.cs).

export interface AppInfo {
  name: string;
  version: string;
  displayVersion: string;
  publisher: string;
  logo: string;
  isDesktop: boolean;
  isPortable: boolean;
  languages: string[];
}

export interface PacketRow {
  n: number;
  t: number;
  src: string;
  dst: string;
  proto: string;
  len: number;
  info: string;
  srcPort?: number | null;
  dstPort?: number | null;
  flags?: string[] | null;
  /** Analysis note keys from connection tracking, e.g. "tcp.retransmission", "tcp.dupAck#2". */
  notes?: string[] | null;
  /** Remote domain from DNS answers / TLS SNI. */
  domain?: string | null;
  conn?: string | null;
}

export interface PacketBatch {
  sessionId: string;
  rows: PacketRow[];
  /** Rows sampled away by the server under heavy load (H1). */
  skipped?: number;
}

export interface Endpoint {
  address: string;
  port: number;
}

/** Tracked connection (Core/Tracking/Connection), see TrackingEndpoints.cs. */
export interface ConnectionInfo {
  key: string;
  transport: string;
  client: Endpoint;
  server: Endpoint;
  domain: string | null;
  firstSeen: number;
  lastSeen: number;
  packets: number;
  bytesFromClient: number;
  bytesFromServer: number;
  protocols: string[];
  clientState: string | null;
  serverState: string | null;
  midStream: boolean | null;
  closed: boolean | null;
  reset: boolean | null;
  retransmissions: number | null;
  duplicateAcks: number | null;
  rttAverageMs: number | null;
  tlsServerName: string | null;
  tlsVersion: string | null;
  quicVersion: string | null;
  /** Owning application (A5). Null = not known (yet). */
  app?: string | null;
  appPid?: number | null;
  /** True once the lookup gave up (short-lived socket); false while still trying or for files. */
  appUnknown?: boolean;
}

/** Bookmark with optional note (G4). Target = packet number or connection key. */
export interface Bookmark {
  id: string;
  kind: 'packet' | 'connection';
  target: string;
  note: string;
  createdAt: number;
  updatedAt: number;
}

export interface CaptureFilterPreset {
  id: string;
  expression: string;
}

export interface CaptureFilterCheck {
  valid: boolean | null;
  error: string | null;
}

export interface AppSocketsInfo {
  name: string;
  pids: number[];
  tcp: number;
  udp: number;
  /** "chrome.exe ← explorer.exe": who started this application (Windows). */
  ancestors?: string | null;
}

export interface TcpEventDetails {
  flags: string[];
  rawSeq: number;
  rawAck: number;
  relativeSeq: number | null;
  relativeAck: number | null;
  payloadLength: number;
  window: number;
  clientState: string;
  serverState: string;
  fromClient: boolean;
  duplicateAckCount: number;
}

/** NetEvent as sent by the server (EventDto). */
export interface NetEventDto {
  seq: number;
  kind: string;
  t: number;
  connection: string | null;
  direction: 'unknown' | 'outbound' | 'inbound' | 'local';
  packets: number[];
  summary: string;
  details: (Partial<TcpEventDetails> & { message?: Record<string, unknown>; responseTimeMs?: number | null; rttMs?: number; payloadLength?: number }) | null;
}

export interface EventBatch {
  sessionId: string;
  events: NetEventDto[];
  skipped?: number;
}

export interface ConnectionBatch {
  sessionId: string;
  connections: ConnectionInfo[];
}

export interface ProtocolField {
  key: string;
  value: string;
  offset: number;
  length: number;
  bitMask?: number | null;
  children?: ProtocolField[] | null;
}

export interface ProtocolLayer {
  protocolId: string;
  displayName: string;
  offset: number;
  headerLength: number;
  totalLength: number;
  summary: string;
  fields: ProtocolField[];
}

export interface PacketDetail {
  n: number;
  t: number;
  capturedLength: number;
  originalLength: number;
  linkType: string;
  layers: ProtocolLayer[];
  bytesBase64: string;
}

export type SessionStateName = 'idle' | 'created' | 'running' | 'paused' | 'completed' | 'stopped' | 'failed';

export interface SessionStatus {
  id: string | null;
  state: SessionStateName;
  sourceKind: 'live' | 'file' | 'demo' | 'memory' | null;
  sourceName: string | null;
  packets: number;
  bytes: number;
  packetsPerSecond: number;
  progress: number | null;
  dropped: number;
  managedMemoryBytes: number;
  errorCode: string | null;
  errorDetail: string | null;
  truncated: boolean;
  events?: number;
  connections?: number;
  /** Ring buffer (A6): estimated memory used / limit, packets dropped from the front. */
  bufferBytes?: number;
  bufferLimitBytes?: number;
  evicted?: number;
  firstPacket?: number | null;
  captureFilter?: string | null;
  bookmarks?: number;
  processMapping?: boolean;
}

export type NpcapState = 'ready' | 'notInstalled' | 'versionTooOld' | 'adminRequired' | 'loadFailed';

export interface NpcapStatus {
  state: NpcapState;
  installedVersion: string | null;
  minimumVersion: string;
  adminOnly: boolean;
  isElevated: boolean;
  libraryVersion: string | null;
  detail: string | null;
  canCapture: boolean;
}

export type InterfaceKind = 'ethernet' | 'wiFi' | 'loopback' | 'virtual' | 'other';

export interface CaptureInterface {
  id: string;
  friendlyName: string;
  description: string;
  kind: InterfaceKind;
  addresses: string[];
  macAddress: string | null;
  isUp: boolean;
  hasGateway: boolean;
  isDefault: boolean;
  bytesReceived: number | null;
  bytesSent: number | null;
}

export type ThemeMode = 'dark' | 'light' | 'system' | 'contrast';
export type ColorPalette = 'standard' | 'colorBlind';

export interface AppSettings {
  language: string;
  theme: ThemeMode;
  palette: ColorPalette;
  openInBrowser: boolean;
  lastInterfaceId: string | null;
  disabledPlugins: string[];
  autoUpdateCheck: boolean;
  updateChannel: 'stable' | 'beta';
  uiPacketListLimit: number;
  skippedVersion: string | null;
  lastUpdateCheck: string | null;
  ringBufferMegabytes: number;
  ringBufferPackets: number;
  captureFilter: string | null;
  /** P10 — packet list columns; null = defaults. */
  packetColumns: ColumnSetting[] | null;
  /** P9 — row colouring rules; null = defaults. */
  coloringRules: ColoringRule[] | null;
  colorRows: boolean;
  /** Capture alert rules (stage 13). */
  alertRules?: AlertRule[] | null;
  /** H6 — 'auto' turns the reduced profile on when the UI struggles. */
  performanceMode: 'auto' | 'on' | 'off';
  /** P15 — panel sizes and visibility. */
  layout: Layout;
  /** P17 — interface zoom (0.8–2). */
  uiScale: number;
  /** Item 20 — filters saved by name. */
  savedFilters?: SavedFilter[] | null;
  /** Item 23 — shortcuts the user changed: action id to combination such as "Ctrl+Shift+X". */
  shortcutOverrides?: Record<string, string> | null;
  /** P16 — recently opened files, newest first. */
  recentFiles: RecentFile[];
}

export interface RecentFile {
  name: string;
  path: string | null;
  openedAt: string;
}

export interface PluginEntry {
  id: string;
  name: string;
  version: string;
  kind: 'dissector' | 'analyzer';
  source: string;
  enabled: boolean;
}

export interface ApiErrorBody {
  code: string;
  detail?: string | null;
  npcap?: NpcapStatus;
}

export type UpdatePhase =
  | 'idle' | 'checking' | 'upToDate' | 'available' | 'downloading' | 'verifying' | 'restarting' | 'offline' | 'error';

export interface LocalizedText {
  tr: string;
  en: string;
}

export interface UpdateStatus {
  phase: UpdatePhase;
  currentVersion: string;
  latestVersion: string | null;
  mandatory: boolean;
  skipped: boolean;
  changelog: LocalizedText | null;
  downloadBytes: number;
  lastCheck: string | null;
  channel: 'stable' | 'beta';
  autoCheck: boolean;
  canInstall: boolean;
  cannotInstallReason: string | null;
  errorCode: string | null;
  progress: {
    bytesDone: number;
    bytesTotal: number;
    bytesPerSecond: number;
    elapsedSeconds: number;
    remainingSeconds: number | null;
    item: string | null;
  } | null;
  justUpdated: { fromVersion: string; toVersion: string; changelog: LocalizedText | null; succeeded: boolean | null; error: string | null } | null;
}

export interface SavedFilter { name: string; expression: string; kind: 'display' | 'capture' }
