import { useEffect, useRef, useState } from 'react';
import type { SetupStatus } from '../../api/setup';
import { ArrowLeft, ArrowRight } from 'lucide-react';
import { Landscape, Motif, SetupHeader } from './Motion';
import { useMotion } from './useMotion';
import { Button } from '../../components/ui/Button';
import { useI18n } from '../../i18n';
import { McpTab } from '../Settings/mcp/McpTab';
import { ClaimForm } from './ClaimForm';
import { Capabilities } from './Capabilities';
import { useSetup } from './useSetup';
import './setup.css';

const labels = ['claim', 'checks', 'permissions', 'assistant', 'summary'] as const;

export default function SetupWizard({ initial, refresh, close }: {
  initial: SetupStatus; refresh: () => void; close: () => void;
}) {
  const { t } = useI18n();
  const { step, go, draft, change, checks, busy, failed, retry, reducing, confirmed, confirm } = useSetup(initial);
  const [editing, setEditing] = useState(false);
  const title = useRef<HTMLHeadingElement>(null);
  const screen = useRef<HTMLElement>(null);
  const motion = useMotion();
  const [welcome, setWelcome] = useState(initial.needsClaim);
  const stage = welcome ? 0 : step;
  useEffect(() => {
    if (screen.current) screen.current.scrollTop = 0;
    title.current?.focus({ preventScroll: true });
  }, [stage]);
  const revisit = !initial.needsClaim && !initial.inProgress;
  const canContinue = step === 4 || (checks?.database && (!reducing || confirmed));
  return <main className="setup-screen" ref={screen} data-step={stage} data-still={motion.still}>
    <Landscape />
    <SetupHeader {...motion} />
    <div className="setup-wrap">
      <section key={stage} className="setup-card">
        <Motif step={stage}/>
        {!!stage && <p className="setup-count">{t('setup.progress')} {stage} / 5</p>}
        <h1 ref={title} tabIndex={-1}>{welcome ? t('setup.welcome') :
          step === 5 && checks?.database ? t('setup.done') : t(`setup.${labels[step - 1]}` as const)}</h1>
        {welcome ? <>
          <p className="setup-lead">{t('setup.intro')}</p>
          <Button className="setup-start" variant="primary" onClick={() => setWelcome(false)}>
            {t('setup.start')} <ArrowRight size={19}/>
          </Button>
        </> : step === 1 ? <ClaimForm refresh={refresh} /> : <>
          {step === 4 ? <>
            <p className="setup-lead">{t('setup.mcp')}</p>
            <McpTab onEditing={setEditing} />
          </> : <fieldset disabled={busy} className="setup-fields">
            {step === 5 && <p>{t('setup.review')}</p>}
            {step === 3 && <p>{t('setup.readOnly')}</p>}
            {checks ? <Capabilities checks={checks} policy={draft} step={step} change={change} />
              : checks === null ? <p role="alert">{t('setup.checkError')}</p> : <p role="status">{t('common.loading')}</p>}
            {reducing && <label className="flex gap-3 items-start">
              <input type="checkbox" required checked={confirmed} onChange={e => confirm(e.target.checked)} />
              {t('setup.revoke')}
            </label>}
            <Button variant="secondary" size="sm" onClick={retry}>{t('setup.recheck')}</Button>
          </fieldset>}
          {failed && <div role="alert">{t('setup.saveError')} <Button variant="ghost" onClick={refresh}>{t('common.refresh')}</Button></div>}
          {!editing && <footer className="setup-actions">
            {revisit && step !== 5 && <Button variant="ghost" disabled={busy} onClick={close}>{t('setup.leave')}</Button>}
            {step > 2 && <Button variant="ghost" disabled={busy} onClick={() => go(step - 1)}><ArrowLeft size={16}/>{t('setup.back')}</Button>}
            <Button variant="primary" isLoading={busy} disabled={!canContinue}
              onClick={() => go(step + 1)}>
              {step === 5 ? t(revisit ? 'setup.leave' : 'setup.finish')
                : step === 4 ? t('setup.summary') : step === 3 ? t('setup.apply') : t('setup.next')} <ArrowRight size={17}/>
            </Button>
          </footer>}
        </>}
      </section>
    </div>
    <div className="setup-bottom">
      {stage > 0 && <ol aria-label={t('setup.title')}>{labels.map((key,i) =>
        <li key={key} data-done={i < step} aria-current={step === i + 1 ? 'step' : undefined}>
          <span className="sr-only">{t(`setup.${key}` as const)}</span>
        </li>)}</ol>}
    </div>
  </main>;
}
