import { useEffect, useState } from 'react';
import { accessKeys, setup, type Checks, type Policy, type SetupStatus } from '../../api/setup';

export function useSetup(initial: SetupStatus) {
  const [status, setStatus] = useState(initial);
  const [step, setStep] = useState(initial.needsClaim ? 1 : initial.inProgress ? Math.max(2, Math.min(5, initial.step)) : 2);
  const [draft, change] = useState<Policy>(initial.policy ?? { docker:false, systemd:false, terminal:false, files:false });
  const [checks, setChecks] = useState<Checks | null>();
  const [reload, refresh] = useState(0);
  const [busy, setBusy] = useState(false);
  const [failed, setFailed] = useState(false);
  const [confirmed, confirm] = useState(false);
  const [reviewedMcp, reviewed] = useState(!initial.inProgress || initial.step >= 4 || initial.revision > 2);
  const reducing = step === 3 && accessKeys.some(k =>
    status.policy?.[k] !== draft[k] && (reviewedMcp || status.policy?.[k]));
  const retry = () => {
    setChecks(undefined);
    refresh(n => n + 1);
  };

  useEffect(() => {
    if (step === 1 || step === 4) return;
    const controller = new AbortController();
    setup.checks(controller.signal).then(data => {
      if (!controller.signal.aborted) setChecks(data);
    }).catch(() => {
      if (!controller.signal.aborted) setChecks(null);
    });
    return () => controller.abort();
  }, [step, reload]);

  async function go(next: number) {
    if (busy) return;
    const apply = step === 3 && next === 4;
    if (apply && reducing && !confirmed) return;
    setBusy(true);
    setFailed(false);
    try {
      if (next === 6) {
        if (initial.inProgress) await setup.complete(status.revision);
        window.location.assign(initial.inProgress ? '/dashboard' : '/settings');
        return;
      }
      if (initial.inProgress || apply) {
        const updated = await setup.update(status.revision, next, apply ? draft : status.policy!);
        setStatus(updated);
        if (apply && updated.policy) change(updated.policy);
      }
      setChecks(undefined);
      confirm(false);
      if (next === 4) reviewed(true);
      setStep(next);
    } catch {
      setFailed(true);
    } finally {
      setBusy(false);
    }
  }
  return { step, go, draft, checks, busy, failed, retry, reducing, confirmed, confirm,
    change: (value: Policy) => { confirm(false); change(value); } };
}
