// Shapes returned by /api/analysis/* (stage 8). Mirrors PackWhisper.Insights.Analysis.

export interface RemoteSummary { host: string; country: string | null; connections: number; bytesSent: number; bytesReceived: number }
export interface AppTalk { app: string; connections: number; bytesSent: number; bytesReceived: number; remotes: RemoteSummary[]; countries: string[] }
export interface AppUsage { app: string; connections: number; bytesSent: number; bytesReceived: number; firstSeen: number; lastSeen: number }

export interface Finding {
  id: string;
  level: 'info' | 'notice' | 'warning';
  key: string;
  args: Record<string, string>;
  time: number;
  connection: string | null;
  packets: number[];
}
export interface Thresholds { portScanPorts: number; portScanWindowSeconds: number; failedConnections: number; longNameLength: number; randomNameEntropy: number }
export interface FindingsResult { thresholds: Thresholds; findings: Finding[] }

export interface PlaintextWarning {
  kind: string; host: string; method: string | null; target: string | null; isForm: boolean; hasCredentialsHeader: boolean;
  app: string; time: number; connection: string | null; packet: number;
}

export interface DnsHistoryEntry {
  time: number; name: string; type: string; responseCode: string | null; responseMs: number | null; answers: string[];
  app: string; queryPacket: number; responsePacket: number | null;
}

export interface WaterfallPhase { id: string; startMs: number; durationMs: number; estimated: boolean }
export interface WaterfallRow { label: string; connection: string | null; app: string; phases: WaterfallPhase[] }
export interface WaterfallResult { site: string; totalMs: number; rows: WaterfallRow[]; slowestPhase: string | null; slowestMs: number }

export interface QualityPart { id: string; value: number | null; unit: string; pointsLost: number; maxPoints: number }
export interface QualityResult { score: number | null; rating: string; parts: QualityPart[]; rttSamples: number; dataSegments: number }

export interface TrackerHost { host: string; category: string; connections: number; bytes: number }
export interface TrackerApp { app: string; trackers: number; connections: number; bytes: number; categories: Record<string, number>; hosts: TrackerHost[] }
export interface TrackerResult { list: { name: string; version: string; count: number }; apps: TrackerApp[] }

export interface CaptureSummary {
  label: string; durationSeconds: number; packets: number; connections: number; bytes: number;
  apps: Record<string, number>; countries: Record<string, number>; protocols: Record<string, number>; domains: Record<string, number>;
  avgRttMs: number | null; retransmissionPercent: number | null; quality: number | null;
}
export interface CompareRow { key: string; a: number; b: number; delta: number; change: 'added' | 'removed' | 'changed' | 'same' }
export interface Comparison { a: CaptureSummary; b: CaptureSummary; apps: CompareRow[]; countries: CompareRow[]; protocols: CompareRow[]; domains: CompareRow[] }

export interface ExpertItem { severity: 'error' | 'warning' | 'note' | 'chat'; group: string; key: string; packet: number; connection: string | null; time: number; detail: string }
export interface ExpertCount { severity: ExpertItem['severity']; group: string; key: string; count: number }
export interface ExpertReport { counts: ExpertCount[]; items: ExpertItem[]; truncated: boolean }

export interface HierarchyNode { protocol: string; packets: number; bytes: number; children: HierarchyNode[] }
export interface ConversationRow { key: string; transport: string; a: string; b: string; packets: number; bytesAtoB: number; bytesBtoA: number; start: number; durationSeconds: number }
export interface EndpointRow { address: string; name: string | null; country: string | null; packets: number; bytesSent: number; bytesReceived: number }
export interface LengthBucket { label: string; from: number; to: number; packets: number }
export interface NamedCount { name: string; count: number }
export interface DnsStats { queries: number; responses: number; errors: number; avgResponseMs: number | null; topNames: NamedCount[]; responseCodes: NamedCount[]; recordTypes: NamedCount[] }
export interface HttpStats { requests: number; responses: number; methods: NamedCount[]; statusCodes: NamedCount[]; hosts: NamedCount[] }

export interface StreamChunk { fromClient: boolean; data: string; packet: number; time: number }
export interface FollowedStream { connection: string; chunks: StreamChunk[]; clientBytes: number; serverBytes: number; truncated: boolean; retransmitted: number; decrypted?: boolean
}

/** A file found in a plain HTTP response; its contents are only fetched when the user saves it. */
export interface ExtractedFile {
  connection: string;
  index: number;
  name: string;
  contentType: string;
  status: number;
  size: number;
  sha256: string;
  complete: boolean;
  host: string;
  path: string;
}

/** A voice or video stream over RTP. */
export interface RtpStream {
  id: string;
  source: string;
  destination: string;
  sourcePort: number;
  destinationPort: number;
  ssrc: number;
  payloadType: number;
  codec: string;
  packets: number;
  lost: number;
  lostPercent: number;
  jitterMs: number;
  durationSeconds: number;
  canExportAudio: boolean;
  firstPacket: number;
}

// Stage 16 (items 12-17)
export interface StoryItem { key: string; severity: 'ok' | 'note' | 'warning' | 'error'; values: Record<string, string>; filter?: string | null }
export interface StoryResult { verdict: string; items: StoryItem[] }
export interface TimelineBucket { packets: number; bytes: number; dns: number; newConnections: number; tls: number; http: number; problems: number }
export interface TimelineMark { time: number; kind: string; summary: string; packet: number; problem: boolean }
export interface TimelineResult { startMs: number; endMs: number; bucketMs: number; buckets: TimelineBucket[]; marks: TimelineMark[] }
export interface LatencyRow { group: string; metric: string; count: number; minMs: number; p50Ms: number; p90Ms: number; p99Ms: number; maxMs: number; histogram: number[] }
export interface AppLatencyResult { boundsMs: number[]; rows: LatencyRow[]; groupedBy: string }
export interface TcpFinding { severity: string; key: string; detail: string; packets: number[] }
export interface TcpDiagnosisRow { connection: string; host: string; remote: string; dataSegments: number; rttMinMs: number | null; rttMedianMs: number | null; rttMaxMs: number | null; mss: number | null; findings: TcpFinding[] }
export interface TlsCertificateView { subject: string; issuer: string; notBefore: string; notAfter: string; daysLeft: number; keyAlgorithm: string; keySize: number; signatureAlgorithm: string; selfSigned: boolean; names: string[]; chainLength: number }
export interface TlsConnectionRow { connection: string; host: string; remote: string; version: string | null; cipher: string | null; alpn: string[]; certificate: TlsCertificateView | null; findings: { severity: string; key: string }[] }
export interface TlsReportResult { rows: TlsConnectionRow[]; versions: { name: string; count: number }[]; ciphers: { name: string; count: number }[]; connectionsWithFindings: number }
export interface DnsNameRow { name: string; queries: number; failures: number; unanswered: number; averageMs: number | null; maxMs: number | null }
export interface DnsReportResult { queries: number; answered: number; failures: number; unanswered: number; medianMs: number | null; p90Ms: number | null; names: DnsNameRow[]; problems: DnsNameRow[]; slowest: DnsHistoryEntry[]; encrypted: { kind: string; host: string; connection: string; bytes: number }[] }
