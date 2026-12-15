// Shapes of the /api/tools answers (Stage 11, J1-J6).
export interface ToolsStatus { geo: boolean; oui: boolean; geoAttribution: string; ouiAttribution: string }

export interface SubnetInfo {
  version: string; input: string; address: string; network: string; prefix: number; netmask: string; wildcard: string;
  broadcast: string | null; firstUsable: string; lastUsable: string; totalAddresses: string; usableHosts: string;
  binaryAddress: string; binaryNetwork: string; binaryMask: string;
}
export interface SubnetPart { name: string; requested: number; subnet: SubnetInfo }
export interface SubnetSplit { parts: SubnetPart[]; error: string | null; errorKey: string | null }
export interface SubnetResponse { subnet: SubnetInfo; split: SubnetSplit | null }

export interface IpInfoResult {
  input: string; address: string; version: string; kind: string; isPublic: boolean; country: string | null;
  binary: string; hex: string; reverseName: string | null; subnet: string;
}

export interface PingReply { rttMs: number | null; status: string; from: string | null; ttl: number | null }
export interface PingStats { sent: number; received: number; lossPercent: number; min: number | null; avg: number | null; max: number | null; jitter: number | null; stdDev: number | null }
export interface PingRun { target: string; address: string; replies: PingReply[]; stats: PingStats }

export interface TraceHop { hop: number; address: string | null; name: string | null; country: string | null; avgMs: number | null; silent: boolean; rtts: (number | null)[] }
export interface TraceResponse { target: string; address: string; hops: TraceHop[]; reached: boolean }

export interface DnsRecord { name: string; type: string; ttl: number; data: string }
export interface DnsStep {
  index: number; server: string; serverName: string; transport: string; queryName: string; queryType: string; outcome: string;
  answers: DnsRecord[]; authority: DnsRecord[]; additional: DnsRecord[]; rcode: number;
}
export interface DnsTrace { name: string; type: string; steps: DnsStep[]; final: DnsRecord[]; result: string; errorKey: string | null }

export interface LanSubnet { interface: string; address: string; prefix: number; network: string }
export interface LanDevice { address: string; mac: string; vendor: string | null; hostName: string | null; kind: string; isGateway: boolean; isSelf: boolean }
export interface InventoryDevice { mac: string; name: string | null; note: string | null; lastAddress: string; vendor: string | null; hostName: string | null; kind: string; firstSeen: string; lastSeen: string; scans: number }
export interface LanScan { subnet: string; probed: number; devices: LanDevice[]; errorKey: string | null; newMacs?: string[]; inventory?: InventoryDevice[] }

export interface LatencyStats { medianMs: number; jitterMs: number; maxMs: number; samples: number }
export interface SpeedResult { downloadMbps: number; uploadMbps: number; idle: LatencyStats; loadedDown: LatencyStats | null; loadedUp: LatencyStats | null; bufferbloatMs: number | null; grade: string; error: string | null }

export interface WifiAccessPoint { ssid: string; bssid: string; signalPercent: number; channel: number; band: string; radio: string | null; security: string | null }
export interface ChannelLoad { channel: number; networks: number; overlapping: number; strongestSignal: number }
export interface WifiReport { networks: WifiAccessPoint[]; channels24: ChannelLoad[]; channels5: ChannelLoad[]; suggestedChannel24: number | null; connectedSsid: string | null; error: string | null }
