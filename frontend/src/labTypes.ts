// Shapes of the /api/sim answers (Stage 9). Everything here is simulated, never measured.
export type TcpAlgorithm = 'tahoe' | 'reno' | 'cubic';
export type TcpPhase = 'slowStart' | 'congestionAvoidance' | 'fastRecovery';
export type ArqProtocol = 'stopAndWait' | 'goBackN' | 'selectiveRepeat';
export type LabKind = 'reno' | 'race' | 'window' | 'saw' | 'routing' | 'nat' | 'switch' | 'mac' | 'dns' | 'http' | 'tls' | 'spoof';

export interface TcpParams {
  segments: number; mss: number; rttMs: number; lossRate: number; bandwidthMbps: number; bufferPackets: number;
  initialSsthresh: number; initialCwnd: number; rtoMs: number; seed: number;
}
export interface ArqParams { segments: number; windowSize: number; rttMs: number; txMs: number; lossRate: number; timeoutMs: number; seed: number }

export interface TcpEvent { timeMs: number; kind: string; seq: number; cwnd: number; ssthresh: number; phase: TcpPhase; important: boolean; key: string; args: Record<string, string> }
export interface TcpPoint { timeMs: number; cwnd: number; ssthresh: number; phase: TcpPhase }
export interface TcpStats { durationMs: number; goodputMbps: number; transmissions: number; retransmissions: number; timeouts: number; fastRetransmits: number; queueDrops: number; randomDrops: number; maxCwnd: number; completed: boolean }
export interface TcpResult { algorithm: TcpAlgorithm; params: TcpParams; points: TcpPoint[]; events: TcpEvent[]; stats: TcpStats; eventsTruncated: boolean }

export interface ArqPacket { isAck: boolean; seq: number; label: string; sentMs: number; arriveMs: number | null; retransmission: boolean; outcome: string }
export interface ArqEvent { timeMs: number; side: string; kind: string; seq: number; important: boolean; key: string; args: Record<string, string> }
export interface ArqStats { durationMs: number; transmissions: number; retransmissions: number; unnecessaryRetransmissions: number; dataLost: number; ackLost: number; timeouts: number; efficiency: number; completed: boolean }
export interface ArqResult { protocol: ArqProtocol; params: ArqParams; packets: ArqPacket[]; events: ArqEvent[]; stats: ArqStats }

export interface Preset { id: string; tcp: TcpParams; arq: ArqParams }
/** `routing` .. `http` belong to laboratory II; older files do not have them. */
export interface Scenario {
  kind: LabKind; name: string; algorithm: TcpAlgorithm; tcp: TcpParams; arq: ArqParams;
  routing?: import('./labExtraTypes').RoutingParams; nat?: import('./labExtraTypes').NatParams; switch?: import('./labExtraTypes').SwitchParams;
  mac?: import('./labExtraTypes').MacParams; dns?: import('./labExtraTypes').DnsCacheParams; http?: import('./labExtraTypes').HttpParams;
}
