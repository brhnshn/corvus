import { createContext, useEffect, useState } from 'react';
import { setup, type SetupStatus } from '../api/setup';
import type { AuthStatus } from '../types';

export const RevisitSetup = createContext<(() => void) | null>(null);

export function useSetupGate(auth: AuthStatus | null, publicPage: boolean) {
  const admin = auth?.role === 'admin' && auth.isAuthenticated;
  const enabled = !publicPage && auth?.authEnabled && (!auth.hasUsers || admin);
  const [result, setResult] = useState<{ auth: AuthStatus; status: SetupStatus | null; failed: boolean }>();
  const [editing, edit] = useState<AuthStatus>();
  useEffect(() => {
    if (!enabled || !auth) return;
    const controller = new AbortController();
    setup.status(controller.signal).then(status => {
      if (!controller.signal.aborted) setResult({ auth, status, failed: false });
    }).catch(() => {
      if (!controller.signal.aborted) setResult({ auth, status: null, failed: true });
    });
    return () => controller.abort();
  }, [auth, enabled]);

  const current = enabled && result?.auth === auth ? result : undefined;
  const status = current?.status;
  const managed = admin && status?.policy && status.revision > 0;
  const wizard = status && (status.needsClaim || (managed && (status.inProgress || editing === auth))) ? status : null;
  return {
    loading: enabled && !current,
    failed: current?.failed,
    wizard,
    revisit: managed ? () => edit(auth) : null,
    close: () => edit(undefined),
  };
}
