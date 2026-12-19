import { useState, type FormEvent } from 'react';
import { setup } from '../../api/setup';
import { authApi } from '../../api/auth';
import { Button } from '../../components/ui/Button';
import { useI18n } from '../../i18n';

export function ClaimForm({ refresh }: { refresh: () => void }) {
  const { t } = useI18n();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState(false);
  async function submit(e: FormEvent<HTMLFormElement>) {
    e.preventDefault();
    if (busy) return;
    const fields = new FormData(e.currentTarget);
    const username = String(fields.get('username')).trim();
    const password = String(fields.get('password'));
    const code = String(fields.get('code')).trim();
    setBusy(true);
    setError(false);
    try {
      if (!(await setup.claim({ username, password, code })).success) throw new Error();
    } catch {
      setError(true);
      setBusy(false);
      return;
    }
    // The code is consumed even if sign-in fails. Return to normal login in that case.
    try { await authApi.login({ username, password }); } catch { /* refresh below */ }
    refresh();
  }
  return <form className="setup-claim" onSubmit={submit}>
    <p>{t('setup.codeHelp')}</p>
    <code>docker compose exec corvus ./Corvus.Api --setup-code</code>
    <label className="block">{t('setup.code')}
      <input required name="code" maxLength={128} type="password" autoComplete="one-time-code" className="input mt-2 w-full" />
    </label>
    <label className="block">{t('setup.name')}
      <input required name="username" autoComplete="username" minLength={3} maxLength={80} className="input mt-2 w-full" />
    </label>
    <label className="block">{t('setup.password')}
      <input required name="password" type="password" autoComplete="new-password" minLength={8} maxLength={512} className="input mt-2 w-full" />
    </label>
    {error && <div role="alert">{t('setup.claimFailed')} <Button type="button" variant="ghost" onClick={refresh}>{t('common.refresh')}</Button></div>}
    <Button type="submit" variant="primary" isLoading={busy}>{t('setup.create')}</Button>
  </form>;
}
