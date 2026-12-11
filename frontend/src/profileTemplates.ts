// Network profile templates: ready-made sets of capture and analysis settings for common places.
// A template changes only the settings listed here (capture filter, alert rules, packet columns,
// memory limit); everything else the user has set stays as it is.
import type { AlertRule } from './alerts';
import type { ColumnSetting } from './columns';

export interface ProfileTemplate {
  id: 'home' | 'cafe' | 'quick' | 'longRun';
  captureFilter: string | null;
  alertRules: AlertRule[];
  columns: ColumnSetting[];
  ringBufferMegabytes: number;
}

const STANDARD: ColumnSetting[] = [
  { id: 'no', width: 70 }, { id: 'time', width: 100 }, { id: 'source', width: 150 }, { id: 'destination', width: 170 },
  { id: 'protocol', width: 80 }, { id: 'length', width: 70 }, { id: 'info' },
];

const WITH_APP: ColumnSetting[] = [
  { id: 'no', width: 70 }, { id: 'time', width: 100 }, { id: 'app', width: 120 }, { id: 'source', width: 140 }, { id: 'destination', width: 190 },
  { id: 'protocol', width: 80 }, { id: 'info' },
];

export const PROFILE_TEMPLATES: readonly ProfileTemplate[] = [
  // Home network: look at everything, ask for names, alert on connections that are usually unwelcome from outside.
  {
    id: 'home', captureFilter: null, ringBufferMegabytes: 500, columns: WITH_APP,
    alertRules: [
      { name: 'Remote desktop', filter: 'port:3389', enabled: true },
      { name: 'SSH', filter: 'port:22', enabled: true },
    ],
  },
  // Public Wi-Fi: unencrypted traffic and resets are the interesting things; keep memory modest.
  {
    id: 'cafe', captureFilter: null, ringBufferMegabytes: 250, columns: WITH_APP,
    alertRules: [
      { name: 'Unencrypted HTTP', filter: 'http', enabled: true },
      { name: 'Connection resets', filter: 'event:rst', enabled: true },
      { name: 'Problem packets', filter: 'event:problem', enabled: true },
    ],
  },
  // Quick look at one thing: web and DNS only, small memory, no alerts.
  {
    id: 'quick', captureFilter: 'tcp port 80 or tcp port 443 or udp port 443 or port 53', ringBufferMegabytes: 100, columns: STANDARD,
    alertRules: [],
  },
  // Leave it running for hours: a large ring buffer and alerts for trouble only.
  {
    id: 'longRun', captureFilter: null, ringBufferMegabytes: 1500, columns: STANDARD,
    alertRules: [{ name: 'Problem packets', filter: 'event:problem', enabled: true }],
  },
];

/** Settings patch for a template. */
export function templatePatch(id: ProfileTemplate['id']): { captureFilter: string | null; alertRules: AlertRule[]; packetColumns: ColumnSetting[]; ringBufferMegabytes: number } | null {
  const template = PROFILE_TEMPLATES.find((x) => x.id === id);
  return template
    ? { captureFilter: template.captureFilter, alertRules: template.alertRules.map((r) => ({ ...r })), packetColumns: template.columns.map((c) => ({ ...c })), ringBufferMegabytes: template.ringBufferMegabytes }
    : null;
}
