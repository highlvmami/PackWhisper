// Item 19: the capture wizard dialog. It only asks; main.ts starts the capture with the plan.
import { escapeHtml } from '../format';
import { t } from '../i18n';
import { planCapture, WIZARD_GOALS, WIZARD_MINUTES, type WizardGoal, type WizardPlan } from '../captureWizard';
import type { CaptureInterface } from '../types';

export function openCaptureWizard(
  dialog: HTMLDialogElement,
  interfaces: readonly CaptureInterface[],
  selected: string | null,
  onStart: (interfaceId: string, plan: WizardPlan) => void,
): void {
  dialog.innerHTML = `<form method="dialog" class="capture-wizard">
    <h2>${escapeHtml(t('wizard.title'))}</h2>
    <fieldset><legend>${escapeHtml(t('wizard.q1'))}</legend>
      ${WIZARD_GOALS.map((g, i) => `<label class="check"><input type="radio" name="goal" value="${g}" ${i === 0 ? 'checked' : ''}> ${escapeHtml(t(`wizard.goal.${g}`))}</label>`).join('')}
      <input type="text" name="device" placeholder="${escapeHtml(t('wizard.devicePlaceholder'))}" autocomplete="off" spellcheck="false" hidden>
    </fieldset>
    <label>${escapeHtml(t('wizard.q2'))}<select name="iface">${interfaces.map((i) => `<option value="${escapeHtml(i.id)}" ${i.id === selected ? 'selected' : ''}>${escapeHtml(i.friendlyName)}</option>`).join('')}</select></label>
    <fieldset><legend>${escapeHtml(t('wizard.q3'))}</legend>
      ${WIZARD_MINUTES.map((m, i) => `<label class="check"><input type="radio" name="minutes" value="${m}" ${i === 1 ? 'checked' : ''}> ${escapeHtml(m === 0 ? t('wizard.untilStop') : t('wizard.minutes', { n: m }))}</label>`).join('')}
    </fieldset>
    <p class="muted" data-plan aria-live="polite"></p><p class="warn-note" data-err></p>
    <div class="dialog-actions"><button value="cancel" class="ghost">${escapeHtml(t('savedFilters.cancel'))}</button><button type="button" data-go>${escapeHtml(t('wizard.start'))}</button></div>
  </form>`;
  const form = dialog.querySelector('form')!;
  const val = (n: string): string => (form.querySelector<HTMLInputElement | HTMLSelectElement>(`[name=${n}]:checked, select[name=${n}], input[type=text][name=${n}]`))?.value ?? '';
  const read = () => planCapture({ goal: val('goal') as WizardGoal, device: val('device'), minutes: Number(val('minutes')) });
  const refresh = (): void => {
    const plan = read();
    form.querySelector<HTMLInputElement>('[name=device]')!.hidden = val('goal') !== 'device';
    form.querySelector<HTMLElement>('[data-plan]')!.textContent = plan.error ? '' : t('wizard.plan', { filter: plan.filter ?? t('wizard.noFilter'), when: plan.minutes ? t('wizard.minutes', { n: plan.minutes }) : t('wizard.untilStop') });
    form.querySelector<HTMLElement>('[data-err]')!.textContent = plan.error ? t('wizard.deviceError') : '';
    form.querySelector<HTMLButtonElement>('[data-go]')!.disabled = !!plan.error;
  };
  form.addEventListener('input', refresh);
  form.querySelector<HTMLButtonElement>('[data-go]')!.onclick = () => {
    const plan = read();
    if (plan.error) return;
    dialog.close();
    onStart(val('iface'), plan);
  };
  refresh();
  if (!dialog.open) dialog.showModal();
}
