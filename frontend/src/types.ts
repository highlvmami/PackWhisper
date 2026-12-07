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

export type ThemeMode = 'dark' | 'light' | 'system';

export interface AppSettings {
  language: string;
  theme: ThemeMode;
  openInBrowser: boolean;
  lastInterfaceId: string | null;
  disabledPlugins: string[];
  autoUpdateCheck: boolean;
  updateChannel: 'stable' | 'beta';
  uiPacketListLimit: number;
  skippedVersion: string | null;
  lastUpdateCheck: string | null;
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
