// Items 6 and 7: unencrypted exchanges in this capture, and tracker contact per application over finished live captures.
import { escapeHtml } from '../format';
import { t } from '../i18n';
import { sparkline } from '../healthHistory';
import type { PlaintextWarning } from '../analysisTypes';

export interface PrivacyApp { app: string; trackers: number; connections: number; categories: Record<string, number> }
export interface PrivacyRecord { at: string; durationSeconds: number; apps: PrivacyApp[]; plaintext: Record<string, number> }

/** Trend per application: tracker domains in each of the last captures (0 where the app was not seen). */
export function appTrends(records: readonly PrivacyRecord[]): { app: string; series: number[]; latest: number }[] {
  const names = [...new Set(records.flatMap((r) => r.apps.map((a) => a.app)))];
  return names.map((app) => {
    const series = records.map((r) => r.apps.find((a) => a.app === app)?.trackers ?? 0);
    return { app, series, latest: series[series.length - 1] ?? 0 };
  }).sort((a, b) => b.latest - a.latest || Math.max(...b.series) - Math.max(...a.series));
}

export function privacyHtml(current: readonly PlaintextWarning[], history: readonly PrivacyRecord[]): string {
  const byKind = new Map<string, PlaintextWarning[]>();
  for (const w of current) byKind.set(w.kind, [...(byKind.get(w.kind) ?? []), w]);
  const now = byKind.size === 0
    ? `<div class="an-ok">${escapeHtml(t('an.privacy.noPlain'))}</div>`
    : [...byKind.entries()].map(([kind, list]) => {
        const hosts = [...new Set(list.map((w) => w.host).filter(Boolean))].slice(0, 5).join(', ');
        const forms = list.filter((w) => w.isForm).length;
        return `<article class="an-card an-warning"><div><p><strong>${escapeHtml(t(`an.privacy.kind.${kind}`))}</strong>: ${escapeHtml(t('an.privacy.count', { count: list.length }))}</p>
          <p class="muted">${escapeHtml(t(`an.privacy.why.${kind}`))}${forms ? ' ' + escapeHtml(t('an.privacy.forms', { count: forms })) : ''}</p>
          ${hosts ? `<p class="an-meta">${escapeHtml(hosts)}</p>` : ''}
          <p class="an-meta"><button type="button" class="link" data-packet="${list[0].packet}">${escapeHtml(t('an.privacy.first'))}</button></p></div></article>`;
      }).join('');
  const trends = appTrends(history);
  const table = trends.length === 0
    ? `<div class="empty">${escapeHtml(t('an.privacy.noHistory'))}</div>`
    : `<table class="an-table"><thead><tr><th>${escapeHtml(t('an.privacy.app'))}</th><th class="num">${escapeHtml(t('an.privacy.latest'))}</th><th>${escapeHtml(t('an.privacy.trend'))}</th></tr></thead><tbody>${trends.map((r) =>
        `<tr><td>${escapeHtml(r.app || t('an.unknownApp'))}</td><td class="num">${r.latest}</td><td>${sparkline(r.series, 160, 32)}</td></tr>`).join('')}</tbody></table>`;
  const plainTotal = history.map((r) => Object.values(r.plaintext).reduce((a, b) => a + b, 0));
  return `${`<p class="an-intro">${escapeHtml(t('an.privacy.intro'))}</p>`}<h3>${escapeHtml(t('an.privacy.thisCapture'))}</h3>${now}
    <h3>${escapeHtml(t('an.privacy.over', { count: history.length }))}</h3>${table}
    ${history.length > 1 ? `<p class="muted">${escapeHtml(t('an.privacy.plainTrend'))}</p>${sparkline(plainTotal, 260, 40)}` : ''}
    <p class="muted">${escapeHtml(t('an.privacy.stored'))}</p>
    ${history.length ? `<p><button type="button" class="ghost" data-privacy-clear>${escapeHtml(t('an.privacy.clear'))}</button></p>` : ''}`;
}
