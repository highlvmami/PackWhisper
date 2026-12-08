// Shapes of the /api/sim answers of laboratory II (K1-K6). Everything here is simulated.
export interface RouterNode { id: string; x: number; y: number }
export interface RouterLink { a: string; b: string; cost: number }
export type RoutingAlgorithm = 'linkState' | 'distanceVector';
export interface RoutingParams { nodes: RouterNode[]; links: RouterLink[]; algorithm: RoutingAlgorithm; source: string; breakA: string | null; breakB: string | null; poisonedReverse: boolean; maxRounds: number }
export interface RouteEntry { dest: string; cost: number; nextHop: string | null; settled: boolean }
export interface RoutingTable { router: string; entries: RouteEntry[] }
export interface RouteChange { router: string; dest: string; oldCost: number; newCost: number; nextHop: string | null }
export interface RoutingStep { round: number; phase: string; key: string; args: Record<string, string>; important: boolean; tables: RoutingTable[]; changes: RouteChange[]; highlight: string[]; linkBroken: boolean }
export interface RoutingResult { params: RoutingParams; steps: RoutingStep[]; converged: boolean; rounds: number; messages: number }

export interface NatParams { hosts: number; flows: number; publicIp: string; portStart: number; idleTimeoutS: number; seed: number }
export interface NatEntry { internalIp: string; internalPort: number; externalPort: number; remote: string; expiresS: number }
export interface NatPacket { direction: string; source: string; destination: string; translatedSource: string | null; translatedDestination: string | null; outcome: string }
export interface NatStep { timeS: number; key: string; args: Record<string, string>; important: boolean; packet: NatPacket | null; table: NatEntry[] }
export interface NatResult { params: NatParams; steps: NatStep[]; stats: { mappingsCreated: number; outgoing: number; incoming: number; dropped: number; expired: number; peakTable: number } }

export interface SwitchParams { ports: number; frames: number; agingS: number; moveHost: boolean; seed: number }
export interface MacEntry { mac: string; port: number; expiresS: number }
export interface SwitchFrame { source: string; destination: string; inPort: number }
export interface SwitchStep { timeS: number; key: string; args: Record<string, string>; important: boolean; frame: SwitchFrame | null; action: string; outPorts: number[]; table: MacEntry[] }
export interface SwitchResult { params: SwitchParams; hostMacs: string[]; steps: SwitchStep[]; stats: { learned: number; floods: number; forwards: number; filtered: number; expired: number; moves: number } }

export type MacProtocol = 'pureAloha' | 'slottedAloha' | 'csmaCd';
export interface MacParams { protocol: MacProtocol; stations: number; load: number; frameTicks: number; runTicks: number; seed: number }
export interface MacSegment { station: number; startTick: number; endTick: number; outcome: string }
export interface MacEvent { timeMs: number; key: string; args: Record<string, string>; important: boolean }
export interface SweepPoint { load: number; pureAloha: number; slottedAloha: number; csmaCd: number }
export interface MacResult { params: MacParams; trace: MacSegment[]; events: MacEvent[]; stats: { throughput: number; successes: number; collisions: number; averageAttempts: number }; sweep: SweepPoint[] }

export interface DnsQuery { atS: number; name: string; ttlS: number }
export interface DnsCacheParams { clientRttMs: number; upstreamRttMs: number; ttlS: number; delegationTtlS: number; queries: DnsQuery[] }
export interface DnsCacheEntry { kind: 'answer' | 'domain' | 'tld'; name: string; remainingS: number }
export interface DnsStep { atS: number; name: string; kind: 'hit' | 'miss' | 'expired'; upstreamQueries: number; path: string[]; latencyMs: number; key: string; args: Record<string, string>; important: boolean; cache: DnsCacheEntry[] }
export interface DnsCacheResult { params: DnsCacheParams; steps: DnsStep[]; stats: { hits: number; misses: number; averageHitMs: number; averageMissMs: number } }

export type HttpVersion = 'http11' | 'http2' | 'http3';
export interface HttpParams { resources: number; htmlKb: number; averageKb: number; rttMs: number; bandwidthMbps: number; lossRate: number; tls12: boolean; zeroRtt: boolean; http11Connections: number; seed: number }
export interface HttpTransfer { id: number; name: string; sizeBytes: number; connection: number; requestMs: number; startMs: number; endMs: number; stalls: number }
export interface HttpEvent { timeMs: number; key: string; args: Record<string, string>; important: boolean }
export interface HttpResult { version: HttpVersion; params: HttpParams; transfers: HttpTransfer[]; events: HttpEvent[]; stats: { loadMs: number; htmlDoneMs: number; setupMs: number; connections: number; stalls: number; stallMs: number; completed: boolean } }
